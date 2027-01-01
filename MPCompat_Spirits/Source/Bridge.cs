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
internal static partial class Bridge
{
    private static readonly ConditionalWeakTable<GameComponent,Journal> journals = new();
    private static FieldInfo holder, pending, instance;
    private static MethodInfo entry, enteringClock;
    private static FieldInfo interval, eventCounter, eventCooldown;
    // Six in-game minutes between checks while a return is due.
    private const int RetryTicks = 250;
    [ThreadStatic] private static Frame frame;

    private struct Frame
    {
        internal GameComponent component;
        internal IDisposable scope, clock;
        internal Map home;
        internal Pawn selected;
        internal int site;
        internal IntVec3 cell;

        internal void LeaveHome()
        {
            var oldClock=clock;
            var oldScope=scope;
            clock=scope=null;
            try { oldClock?.Dispose(); }
            finally { oldScope?.Dispose(); }
        }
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
        interval = AccessTools.DeclaredField(type,"tickInterval");
        eventCounter = AccessTools.DeclaredField(type,"tickCounterEvent");
        eventCooldown = AccessTools.DeclaredField(type,"ticksToNextEventFixed");
        enteringClock = AccessTools.DeclaredMethod(core.GetType("ColonyTogether.ColonyClocks",true),
            "Entering",new[]{typeof(Map)});
        if(interval?.FieldType!=typeof(int) || eventCounter?.FieldType!=typeof(int) ||
           eventCooldown?.FieldType!=typeof(int) || enteringClock?.IsStatic!=true ||
           !typeof(IDisposable).IsAssignableFrom(enteringClock.ReturnType))
            throw new MissingMemberException("Unexpected Spirit timer or colony clock");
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
        // The native branch always rolls a new interval on exit, even in daylight.
        // Gate just its comparison. Both counters and the separate death loop still run.
        int compare = code.FindIndex(i=>i.LoadsField(interval)) + 1;
        if(compare<4 || compare>=code.Count || code[compare].opcode!=OpCodes.Cgt ||
           !code[compare-3].LoadsField(AccessTools.DeclaredField(interval.DeclaringType,"tickCounter")))
            throw new InvalidOperationException("Unexpected Spirit Moon interval comparison");
        code[compare].opcode=OpCodes.Call;
        code[compare].operand=AccessTools.DeclaredMethod(typeof(Bridge),nameof(ReturnDue));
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
        Change(AccessTools.PropertyGetter(typeof(IntRange),nameof(IntRange.RandomInRange)),nameof(NextInterval));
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
        var current = frame;
        frame = __state;
        current.LeaveHome();
    }

    // The native interval roll ends the moon branch. Restore world context here,
    // before unrelated corpse handling in this same tick. End also runs on exceptions.
    private static int NextInterval(ref IntRange range)
    {
        frame.LeaveHome();
        if(frame.selected!=null) RecordReturn();
        return range.RandomInRange;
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

    // Keep the native counter above its saved interval while waiting. This also
    // survives reloads without a new countdown or a second copy of the pawn.
    private static bool ReturnDue(int counter, int limit)
    {
        if(counter<=limit) return false;
        var component=frame.component;
        if(component==null) return true; // solo
        if((counter-limit-1)%RetryTicks!=0) return false;
        if(Queue(component) is not {Count: >0}) return true; // empty cycle
        if((int)eventCounter.GetValue(component)<=(int)eventCooldown.GetValue(component)) return false;
        return ChooseHome()!=null;
    }

    private static IDisposable EnterClock(Map map) =>
        (IDisposable)enteringClock.Invoke(null,new object[]{map});

    private static Map ChooseHome()
    {
        if(frame.component == null) return Find.AnyPlayerHomeMap;
        if(frame.home!=null) return frame.home;
        var queue = Queue(frame.component);
        var journal=journals.GetOrCreateValue(frame.component);
        journal.Waiting.Clear();
        var choices = new List<(Pawn pawn, Map map, int site)>();
        for(int i=0;i<queue.Count;i++)
            if(queue[i] is Pawn p && !p.Dead && !p.Destroyed && !p.Spawned && p.Faction?.deactivated == false &&
                ColonyHomes.TryResolve(p.Faction,out var site,out var home)) choices.Add((p,home,site));
        // A daylight or blocked home must not consume another colony's night.
        // Random order preserves one random return among eligible spirits.
        choices.Shuffle();
        foreach(var choice in choices)
        {
            frame.scope=Multiplayer.ColonyScope(choice.pawn.Faction);
            try
            {
                if(Faction.OfPlayerSilentFail!=choice.pawn.Faction) continue;
                frame.clock=EnterClock(choice.map);
                if(GenCelestial.CurCelestialSunGlow(choice.map) is not <= 0.4f)
                {
                    journal.Waiting[choice.pawn.thingIDNumber]=Phase.Daylight;
                    continue;
                }
                object[] args={choice.map,IntVec3.Invalid};
                if(entry.Invoke(frame.component,args) is not true || args[1] is not IntVec3 cell ||
                    !cell.IsValid || !cell.InBounds(choice.map))
                {
                    journal.Waiting[choice.pawn.thingIDNumber]=Phase.Blocked;
                    continue;
                }
                frame.site=choice.site;
                frame.cell=cell;
                frame.selected=choice.pawn;
                frame.home=choice.map;
                return frame.home;
            }
            finally
            {
                // Keep the selected colony and its clock through the native moon and spawn.
                if(frame.home==null) frame.LeaveHome();
            }
        }
        return null;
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
