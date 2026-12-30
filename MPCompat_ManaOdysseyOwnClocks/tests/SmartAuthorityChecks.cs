using System;
using System.Collections;
using Verse.AI;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

internal static partial class NativeCastChecks
{
    private static Thing foreignPawn;
    private static Thing friendlyPawn;
    private static bool hostileFactions;
    private static Faction currentView, seenByThink;
    private sealed class RestoreView(Faction previous) : IDisposable
    {
        public void Dispose() => currentView = previous;
    }
    private static bool ReadView(ref Faction __result) { __result = currentView; return false; }
    private static bool EnterView(object __0, ref IDisposable __result)
    {
        __result = new RestoreView(currentView);
        currentView = (Faction)__0;
        return false;
    }
    private static bool SeeThink()
    {
        seenByThink = Faction.OfPlayer;
        return false;
    }

    private static void SmartAuthorityChecks(Assembly mana, Type smart, Pawn caster, Def spell, Action<bool, string> check)
    {
        var stubs = new Harmony("isolated.manaodyssey.smart.authority.stubs");
        var thingColony = AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.ThingColony));
        var hostileTo = AccessTools.Method(typeof(GenHostility), nameof(GenHostility.HostileTo), new[] { typeof(Thing), typeof(Thing) });
        stubs.Patch(thingColony, new HarmonyMethod(typeof(NativeCastChecks), nameof(SmartColony)) { priority = Priority.First });
        stubs.Patch(hostileTo, new HarmonyMethod(typeof(NativeCastChecks), nameof(SmartHostility)) { priority = Priority.First });
        var factionField = AccessTools.Field(typeof(Thing), "factionInt");
        var ai = mana.GetType("ManaOdyssey.ManaCastAI", throwOnError: true);
        var tryCast = AccessTools.DeclaredMethod(ai, "TryCast");
        bool oldHost = host, oldSession = inSession;
        try
        {
            Faction anotherFaction = new Faction { def = caster.Faction.def };
            foreignPawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            friendlyPawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            factionField.SetValue(foreignPawn, anotherFaction);
            factionField.SetValue(friendlyPawn, caster.Faction);

            inSession = true;
            currentView = anotherFaction;
            stubs.Patch(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)),
                prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(ReadView)));
            stubs.Patch(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.ColonyScope)),
                prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(EnterView)));
            // Inspect the faction at the point where Smart would start picking spells,
            // without simulating the rest of the map in this console test.
            var think = AccessTools.DeclaredMethod(ai, "Think");
            stubs.Patch(think, prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(SeeThink)) { priority = Priority.First - 1 });
            stubs.Patch(AccessTools.DeclaredMethod(smart, "AfterThink"),
                prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(Skip)));
            host = false;
            think.Invoke(null, new object[] { caster });
            check(seenByThink == null && currentView == anotherFaction, "guest does not enter the mage decision loop");
            host = true;
            think.Invoke(null, new object[] { caster });
            check(seenByThink == caster.Faction && currentView == anotherFaction,
                "visiting mage uses the caster faction and restores the map faction after Think");
            host = false;
            check(!Try(caster, "heal self"), "guest cannot start a Mana AI cast");
            var beforeJob = AccessTools.DeclaredMethod(smart, "BeforeFindJob");
            check((bool)beforeJob.Invoke(null, new object[] { null }), "guest Smart queue permits ordinary job search");

            host = true;
            check(SmartAuthority.WorkAllowed(caster.Faction, caster.Faction, "ripen") &&
                !SmartAuthority.WorkAllowed(caster.Faction, anotherFaction, "ripen") &&
                !SmartAuthority.WorkAllowed(caster.Faction, anotherFaction, "excavate") &&
                !SmartAuthority.WorkAllowed(caster.Faction, anotherFaction, "repair"),
                "visiting mages leave the other colony's crops, mining orders and repairs alone");
            check(SmartAuthority.WorkAllowed(caster.Faction, anotherFaction, "sap"),
                "visiting mages can still care for their own party");
            check(SmartAuthority.AllowedTarget(caster, friendlyPawn, false), "automatic healing may target the caster's own colony");
            check(!Try(foreignPawn, "heal visitor"), "host denies automated care aimed at another player faction");
            var pending = (IDictionary)AccessTools.Field(smart, "pending").GetValue(null);
            var order = Activator.CreateInstance(smart.GetNestedType("Pending", BindingFlags.NonPublic));
            AccessTools.Field(order.GetType(), "args").SetValue(order, new object[] { caster, spell, new LocalTargetInfo(caster) });
            var tracker = (Pawn_JobTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_JobTracker));
            AccessTools.Field(typeof(Pawn_JobTracker), "pawn").SetValue(tracker, caster);
            pending[caster] = order;
            check((bool)beforeJob.Invoke(null, new object[] { tracker }) && !pending.Contains(caster) && currentView == anotherFaction,
                "disabling PEACE discards a pending cast and permits normal work");
            var marked = (IList)AccessTools.Method(smart, "PeaceOf").Invoke(null, new object[] { caster.AllComps[0], true });
            marked.Add(spell);
            AccessTools.Field(order.GetType(), "healFor").SetValue(order, foreignPawn);
            pending[caster] = order;
            check((bool)beforeJob.Invoke(null, new object[] { tracker }) && !pending.Contains(caster),
                "a queued cell heal remembers its patient and rejects another colony");
            marked.Clear();
            check(!SmartAuthority.AllowedTarget(caster, foreignPawn, true), "a nonhostile separate player faction is spared by automation");
            hostileFactions = true;
            check(SmartAuthority.AllowedTarget(caster, foreignPawn, true), "a hostile separate player faction remains eligible for enemy combat");
            check(!Try(foreignPawn, "heal formerly allied patient"), "a queued heal is denied after the patient becomes hostile");
            factionField.SetValue(foreignPawn, caster.Faction);
            check(!SmartAuthority.AllowedTarget(caster, foreignPawn, false), "distinct ownership records remain separate even with a shared faction");
        }
        finally
        {
            host = oldHost;
            inSession = oldSession;
            foreignPawn = null;
            friendlyPawn = null;
            hostileFactions = false;
            currentView = seenByThink = null;
            stubs.UnpatchAll(stubs.Id);
        }

        bool Try(Thing target, string reason) =>
            (bool)tryCast.Invoke(null, new object[] { caster, spell, new LocalTargetInfo(target), reason, LocalTargetInfo.Invalid });
    }

    private static bool SmartColony(object __0, ref int __result)
    {
        __result = ReferenceEquals(__0, foreignPawn) ? 2 : 1;
        return false;
    }

    private static bool SmartHostility(Thing __0, Thing __1, ref bool __result)
    {
        __result = hostileFactions && (ReferenceEquals(__0, foreignPawn) || ReferenceEquals(__1, foreignPawn));
        return false;
    }
}
