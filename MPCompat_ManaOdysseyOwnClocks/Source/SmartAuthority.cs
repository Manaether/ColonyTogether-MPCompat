using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

namespace MPCompat_ManaOdysseyOwnClocks
{
    internal static class SmartAuthority
    {
        private static FieldInfo trackerPawn;
        private static PropertyInfo corePawn;
        private static Type castComp;
        private static MethodInfo peaceOf;
        private static IDictionary pending;
        private static FieldInfo pendingArgs;
        private static FieldInfo pendingPatient;
        private static MethodInfo forgetTurrets;
        private static MethodInfo leaving;
        private static MethodInfo smartResetMind;
        private static MethodInfo roleOf;
        private static FieldInfo castField, whoField;
        private static int hostileRoles;
        private static object enemies;
        private static readonly List<IDictionary> histories = new List<IDictionary>();
        private static System.WeakReference<Game> historyGame;

        [ThreadStatic] private static Pawn actor;

        private static bool MaySimulate() => !Multiplayer.InSession || Multiplayer.IsHost;

        internal static void Install(Harmony harmony, Assembly mana, Type smart)
        {
            var ai = mana.GetType("ManaOdyssey.ManaCastAI", throwOnError: true);
            var core = mana.GetType("ManaOdyssey.Core.CompManaCore", throwOnError: true);
            trackerPawn = AccessTools.Field(typeof(Pawn_JobTracker), "pawn");
            corePawn = AccessTools.Property(core, "Pawn");
            castComp = mana.GetType("ManaOdyssey.CompManaCast", throwOnError: true);
            var pendingType = smart.GetNestedType("Pending", BindingFlags.NonPublic);
            pending = (IDictionary)AccessTools.DeclaredField(smart, "pending").GetValue(null);
            pendingArgs = AccessTools.DeclaredField(pendingType, "args");
            pendingPatient = AccessTools.DeclaredField(pendingType, "healFor");

            HarmonyMethod Hook(string name, int priority = Priority.Normal) =>
                new HarmonyMethod(typeof(SmartAuthority), name) { priority = priority };
            MethodInfo Required(Type type, string name) =>
                AccessTools.DeclaredMethod(type, name) ?? throw new MissingMethodException(type.FullName, name);
            void Scope(MethodInfo method, string prefix, string postfix = null) =>
                harmony.Patch(method, Hook(prefix, Priority.First),
                    postfix == null ? null : Hook(postfix, Priority.Last),
                    finalizer: Hook(nameof(Leave), Priority.Last));

            foreach (var name in new[] { "Think", "React" })
                Scope(Required(ai, name), nameof(EnterSimulation));
            // Think's Harmony postfix still runs when a prefix skips the original.
            harmony.Patch(Required(smart, "AfterThink"), Hook(nameof(AllowSimulation)));
            // A guard on TryCast covers Native AI, Smart's direct casts, and the queue replay.
            roleOf = Required(ai, "RoleOf");
            hostileRoles = Convert.ToInt32(Enum.Parse(roleOf.ReturnType, "Attack, Counter"));
            castField = mana.GetType("ManaOdyssey.SpellDef", true).GetField("cast");
            whoField = castField.FieldType.GetField("who");
            enemies = Enum.Parse(whoField.FieldType, "Enemies");
            harmony.Patch(Required(ai, "TryCast"), Hook(nameof(AllowCast), Priority.First));
            // Smart sometimes converts a Thing to a cell before calling TryCast.
            harmony.Patch(Required(smart, "CastAt"), Hook(nameof(AllowChoice)));
            harmony.Patch(Required(smart, "PeaceRule"), Hook(nameof(AllowWork)));
            Scope(Required(smart, "BeforeFindJob"), nameof(EnterQueuedJob));
            Scope(Required(smart, "AfterSummonDefend"), nameof(EnterSummonDefend), nameof(CheckSummonTarget));
            Scope(Required(smart, "AfterSearchDestroyJob"), nameof(EnterSimulation));
            harmony.Patch(Required(smart, "ActiveTurrets"), Hook(nameof(ScanTurrets), Priority.First));
            harmony.Patch(Required(smart, "AnyThreat"), Hook(nameof(AnyThreat), Priority.First));
            harmony.Patch(Required(smart, "ThreatWithin"), Hook(nameof(ThreatWithin), Priority.First));
            foreach (var name in new[] { "BeforeTeleported", "AfterTeleported" })
                Scope(Required(smart, name), nameof(EnterSimulation));
            Scope(Required(smart, "BeforeSetMana"), nameof(EnterManaTrace));
            harmony.Patch(Required(smart, "BeforeLand"), Hook(nameof(AllowSimulation)));
            Scope(Required(smart, "AfterLearn"), nameof(EnterLearning));
            harmony.Patch(Required(smart, "Now"), Hook(nameof(MapTime)));

            peaceOf = Required(smart, "PeaceOf");
            leaving = Required(smart, "Leaving");
            smartResetMind = Required(ai, "Forget");
            forgetTurrets = Required(smart, "ForgetTurrets");
            foreach (var name in new[] {
                "pending", "stamps", "summonScan", "summonThink", "chase", "healedAt",
                "healTries", "wardTried", "blinkLast", "blinkTick", "preTeleport",
                "travelMarks", "guardMemo", "piperOurs", "refusedUntil", "reachDropped",
                "turretHits", "turretShots", "turretFails", "turretWait"
            })
                if (AccessTools.DeclaredField(smart, name)?.GetValue(null) is IDictionary table)
                    histories.Add(table);
        }

        private sealed class ActorScope
        {
            internal Pawn previous;
            internal IDisposable colony;
            internal Job existingJob;
        }

        private static ActorScope Enter(Pawn pawn)
        {
            if (!Multiplayer.InSession || pawn == null)
                return null;

            ClearHistoryIfGameChanged();
            var faction = pawn.Faction;
            var state = new ActorScope { previous = actor };
            if (faction?.def?.isPlayer == true && faction != Faction.OfPlayer)
                state.colony = Multiplayer.ColonyScope(faction);
            actor = pawn;
            return state;
        }

        private static void ClearHistoryIfGameChanged()
        {
            var game = Current.Game;
            if (historyGame != null && historyGame.TryGetTarget(out var previous) && ReferenceEquals(previous, game))
                return;
            foreach (var table in histories)
                table.Clear();
            forgetTurrets.Invoke(null, null);
            smartResetMind.Invoke(null, null);
            historyGame = new System.WeakReference<Game>(game);
        }

        private static bool EnterSimulation(object __0, out ActorScope __state) =>
            EnterSimulationFor(__0 as Pawn, out __state);

        private static bool EnterSimulationFor(Pawn pawn, out ActorScope state)
        {
            bool allowed = MaySimulate();
            state = allowed ? Enter(pawn) : null;
            return allowed;
        }

        private static bool EnterQueuedJob(object __0, out ActorScope __state, ref bool __result)
        {
            __state = null;
            if (pending.Count == 0) return true;
            var pawn = __0 == null ? null : trackerPawn.GetValue(__0) as Pawn;
            if (EnterSimulationFor(pawn, out __state))
            {
                if (__state != null && pending[pawn] is object cast && !PendingStillAllowed(pawn, cast))
                    pending.Remove(pawn);
                return true;
            }
            // Smart's method is itself a prefix. A guest should continue normal job search.
            __result = true;
            return false;
        }

        private static bool EnterSummonDefend(object __0, Job __1, out ActorScope __state)
        {
            bool allowed = EnterSimulationFor(__0 as Pawn, out __state);
            if (__state != null)
                __state.existingJob = __1;
            return allowed;
        }

        private static bool PendingStillAllowed(Pawn pawn, object cast)
        {
            if (pendingArgs.GetValue(cast) is not object[] args || args.Length < 3 || args[0] != pawn ||
                args[2] is not LocalTargetInfo target || !AllowChoice(pawn, args[1], target.Thing))
                return false;
            if (pendingPatient.GetValue(cast) is Thing patient && !AllowedTarget(pawn, patient, false))
                return false;
            // All paths that defer casts are in Smart's PEACE phase.
            var comp = pawn.AllComps.Find(castComp.IsInstanceOfType);
            return comp != null && peaceOf.Invoke(null, new object[] { comp, false }) is IList active && active.Contains(args[1]);
        }

        private static bool EnterManaTrace(object __0, out ActorScope __state) =>
            EnterSimulationFor((__0 as ThingComp)?.parent as Pawn, out __state);

        private static bool EnterLearning(object __0, out ActorScope __state) =>
            EnterSimulationFor(corePawn.GetValue(__0) as Pawn, out __state);

        private static void Leave(ActorScope __state)
        {
            if (__state == null)
                return;
            actor = __state.previous;
            __state.colony?.Dispose();
        }

        private static bool ScanTurrets(object __0, ref List<object> __result)
        {
            if (!Multiplayer.InSession || actor?.Faction == null || __0 is not Map map)
                return true;

            // The upstream cache is keyed only by map and the traditional player faction.
            // Separate colonies on the same map need each mage's own attack targets.
            var turrets = new List<object>();
            foreach (IAttackTarget candidate in map.attackTargetsCache.GetPotentialTargetsFor(actor))
                if (candidate.Thing is Building_Turret turret && !turret.Destroyed &&
                    turret.Spawned && turret.Map == map && !turret.Position.Fogged(map) && turret.HostileTo(actor) &&
                    GenHostility.IsActiveThreatTo(candidate, actor.Faction))
                    turrets.Add(turret);
            __result = turrets;
            return false;
        }

        private static bool AnyThreat(object __0, ref bool __result) =>
            ActiveThreat(actor, __0 as Map, float.MaxValue, ref __result);

        private static bool ThreatWithin(object __0, object __1, float __2, ref bool __result) =>
            ActiveThreat(__0 as Pawn, __1 as Map, __2, ref __result);

        private static bool ActiveThreat(Pawn pawn, Map map, float range, ref bool result)
        {
            if (!Multiplayer.InSession || pawn?.Faction == null || map == null)
                return true;

            result = false;
            foreach (IAttackTarget candidate in map.attackTargetsCache.GetPotentialTargetsFor(pawn))
            {
                var target = candidate.Thing;
                if (target == null || !target.Spawned || !target.HostileTo(pawn) || target.Position.Fogged(map) ||
                    range != float.MaxValue && !target.Position.InHorDistOf(pawn.Position, range) ||
                    !GenHostility.IsActiveThreatTo(candidate, pawn.Faction))
                    continue;
                if (target is Pawn hostile && (hostile.Downed || hostile.Dead ||
                    leaving.Invoke(null, new object[] { hostile }) is true))
                    continue;
                result = true;
                break;
            }
            return false;
        }

        private static bool MapTime(ref int __result)
        {
            if (!Multiplayer.InSession)
                return true;
            // Do not feed distinct clocks into Smart's single-player rewind detector.
            __result = ClockBridge.NowForThing(actor);
            return false;
        }

        private static bool AllowSimulation() => MaySimulate();

        private static bool AllowCast(Pawn __0, Def __1, LocalTargetInfo __2) =>
            AllowChoice(__0, __1, __2.Thing);

        private static bool AllowChoice(object __0, object __1, object __2)
        {
            if (!Multiplayer.InSession) return true;
            if (!Multiplayer.IsHost || __0 is not Pawn caster) return false;
            if (__2 is not Thing target || caster == target || caster.Faction?.def?.isPlayer != true) return true;
            if (target is Corpse corpse && corpse.InnerPawn != null) target = corpse.InnerPawn;
            if (target is Pawn patient && patient.IsPrisoner && patient.HostFaction?.def?.isPlayer == true)
                return patient.HostFaction == caster.Faction && SameOwner(caster, target);
            if (target.Faction?.def?.isPlayer != true) return true;
            // Hostility alone cannot turn a queued heal into an attack.
            bool offensive = caster.Faction != target.Faction && __1 is Def spell &&
                castField.GetValue(spell) is object cast && (enemies.Equals(whoField.GetValue(cast)) ||
                (Convert.ToInt32(roleOf.Invoke(null, new object[] { spell })) & hostileRoles) != 0);
            return AllowedTarget(caster, target, offensive);
        }

        // Zone, weather, resource and building orders often carry just a cell.
        // Visiting mages can still fight and treat their own people.
        private static bool AllowWork(object __0, string __3) =>
            !Multiplayer.InSession || (Multiplayer.IsHost && __0 is Pawn mage &&
                WorkAllowed(mage.Faction, mage.Map?.ParentFaction, __3));

        internal static bool WorkAllowed(Faction faction, Faction home, string kind) =>
            home?.def?.isPlayer != true || faction == home || kind is not (
                "quarry" or "excavate" or "fertile" or "hearth" or "purge" or "sunshaft" or "vanes" or
                "till" or "clearsky" or "lumber" or "smelt" or "preserve" or "freshair" or "repair" or
                "charge" or "harvest" or "ripen" or "servant" or "prison" or "firework" or "fire");

        internal static bool AllowedTarget(Pawn caster, Thing target, bool offensive)
        {
            if (caster == null || target == null || ReferenceEquals(caster, target))
                return true;
            var casterFaction = caster.Faction;
            var targetFaction = target.Faction;
            if (casterFaction?.def?.isPlayer != true || targetFaction?.def?.isPlayer != true)
                return true;
            if (casterFaction != targetFaction)
                return offensive && target.HostileTo(caster);
            return SameOwner(caster, target);
        }

        private static bool SameOwner(Pawn caster, Thing target)
        {
            int from = Multiplayer.ThingColony(caster);
            int to = Multiplayer.ThingColony(target);
            // CT returns -1 in cooperative play with settlement ownership off.
            return from == to && (from > 0 || from == -1);
        }

        private static void CheckSummonTarget(object __0, ref Job __1, ActorScope __state)
        {
            if (__state != null && __state.existingJob == null && __0 is Pawn summon &&
                __1?.targetA.Thing is Thing target &&
                (!target.HostileTo(summon) || !AllowedTarget(summon, target, true)))
                __1 = null;
        }
    }
}
