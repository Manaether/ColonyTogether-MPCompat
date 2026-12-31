using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_Spirits;

// Keep the native moon, interval, effects, spawn and letter. Only the authoritative
// game may handle deaths or choose who goes to which home.
internal static class Bridge
{
    private static readonly ConditionalWeakTable<GameComponent,Journal> journals = new();
    private static FieldInfo holder, pending, instance;
    private static MethodInfo entry;
    [ThreadStatic] private static Frame frame;

    private struct Frame
    {
        internal GameComponent component;
        internal IDisposable scope;
        internal Pawn selected;
        internal IntVec3 cell;
    }

    internal static void Install(Assembly red, Assembly core, Harmony harmony)
    {
        ColonyHomes.Bind(core);
        var type = red.GetType("REDSpirit.GameComponent_SpiritPawns",true);
        var hediff = red.GetType("REDSpirit.Hediff_Spirit",true);
        holder = AccessTools.DeclaredField(type,"innerContainer");
        pending = AccessTools.DeclaredField(type,"listOfPawnsThatDied");
        instance = AccessTools.DeclaredField(type,"Instance");
        entry = AccessTools.DeclaredMethod(type,"TryFindEntryCell",new[]{typeof(Map),typeof(IntVec3).MakeByRefType()});
        if(holder?.FieldType != typeof(ThingOwner) || pending?.FieldType != typeof(List<Pawn>) ||
           instance?.FieldType != type || !instance.IsStatic || entry?.ReturnType != typeof(bool))
            throw new MissingMemberException("Unexpected Spirit storage");
        HarmonyMethod Hook(string name) => new(typeof(Bridge),name);
        harmony.Patch(AccessTools.DeclaredMethod(type,"GameComponentTick"),prefix:Hook(nameof(Begin)),
            transpiler:Hook(nameof(Calls)),finalizer:Hook(nameof(End)));
        harmony.Patch(AccessTools.DeclaredMethod(type,"ExposeData"),postfix:Hook(nameof(Expose)));
        harmony.Patch(AccessTools.DeclaredMethod(hediff,"Notify_PawnDied"),postfix:Hook(nameof(DeathObserved)));
    }

    private static IEnumerable<CodeInstruction> Calls(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        void Change(MethodInfo old, string name)
        {
            var call = code.Single(i => i.Calls(old));
            call.opcode = OpCodes.Call;
            call.operand = AccessTools.DeclaredMethod(typeof(Bridge),name);
        }
        var pick = code.Select(i=>i.operand).OfType<MethodInfo>().Single(m => m.DeclaringType == typeof(GenCollection)
            && m.Name == "RandomElement" && m.ReturnType == typeof(Thing)
            && m.GetParameters() is [{ParameterType:var t}] && t == typeof(IEnumerable<Thing>));
        Change(AccessTools.PropertyGetter(typeof(Find),"AnyPlayerHomeMap"),nameof(ChooseHome));
        Change(pick,nameof(ChoosePawn));
        Change(entry,nameof(EntryCell));
        Change(AccessTools.PropertyGetter(typeof(Pawn),"Corpse"),nameof(NativeCorpse));
        return code;
    }

    private static bool Host => Recovery.CanProcess(Multiplayer.InSession,Multiplayer.IsHost,
        Current.ProgramState == ProgramState.Playing && Scribe.mode == LoadSaveMode.Inactive);
    private static ThingOwner Queue(GameComponent c) => (ThingOwner)holder.GetValue(c);
    private static List<Pawn> Pending(GameComponent c) => (List<Pawn>)pending.GetValue(c);

    private static bool Begin(GameComponent __instance, out Frame __state)
    {
        __state = frame;
        frame = default;
        if(!Multiplayer.InSession) return true;
        if(!Host) return false;
        frame.component = __instance;
        var state = journals.GetOrCreateValue(__instance);
        if(state.Due(Find.TickManager.TicksGame))
            state.Pump(Queue(__instance),Pending(__instance));
        return true;
    }

    private static void End(Frame __state)
    {
        var scope = frame.scope;
        frame = __state;
        scope?.Dispose();
    }

    private static void Expose(GameComponent __instance) =>
        journals.GetOrCreateValue(__instance).Expose();

    private static void DeathObserved(Hediff __instance)
    {
        if(!Host || __instance.pawn?.Faction?.def?.isPlayer != true ||
           instance.GetValue(null) is not GameComponent component ||
           Pending(component)?.Contains(__instance.pawn) != true) return;
        journals.GetOrCreateValue(component).Observe(__instance.pawn);
    }

    // The original loop drops or destroys a player pawn if observed from
    // another colony's faction scope. Never process it a second time.
    private static Corpse NativeCorpse(Pawn pawn)
    {
        if(frame.component == null || pawn.Faction?.def?.isPlayer != true) return pawn.Corpse;
        // A legitimate pending corpse can predate host activation. Only take over
        // a native job which would actually run. Never infer a lost pawn here.
        if(pawn.Dead && !pawn.Discarded && pawn.Corpse?.Map != null)
            journals.GetOrCreateValue(frame.component).Observe(pawn);
        return null;
    }

    private static Map ChooseHome()
    {
        if(frame.component == null) return Find.AnyPlayerHomeMap;
        var queue = Queue(frame.component);
        var choices = new List<(Pawn pawn, Map map)>();
        for(int i=0;i<queue.Count;i++)
            if(queue[i] is Pawn p && !p.Dead && !p.Destroyed && !p.Spawned && p.Faction?.deactivated == false &&
                ColonyHomes.TryResolve(p.Faction,out _,out var home)) choices.Add((p,home));
        if(choices.Count==0) return null;
        var choice = choices.RandomElement();
        frame.scope = Multiplayer.ColonyScope(choice.pawn.Faction);
        if(Faction.OfPlayerSilentFail != choice.pawn.Faction) return null;
        object[] args = {choice.map,IntVec3.Invalid};
        if(entry.Invoke(frame.component,args) is not true || args[1] is not IntVec3 cell ||
            !cell.IsValid || !cell.InBounds(choice.map)) return null;
        frame.cell = cell;
        frame.selected = choice.pawn;
        return choice.map;
    }

    private static Thing ChoosePawn(IEnumerable<Thing> source) =>
        frame.component == null ? source.RandomElement() : frame.selected;

    private static bool EntryCell(GameComponent component, Map map, out IntVec3 cell)
    {
        if(frame.component != null)
        {
            cell = frame.cell;
            return true;
        }
        object[] args = {map,IntVec3.Invalid};
        bool found = (bool)entry.Invoke(component,args);
        cell = (IntVec3)args[1];
        return found;
    }
}
