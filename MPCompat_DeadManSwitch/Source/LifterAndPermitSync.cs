using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_DeadManSwitch
{
    internal static class LifterAndPermitSync
    {
        private const int ArrivalLifterLanding = 0;
        private const int ArrivalNull = 1;
        private const int ArrivalFormCaravan = 2;
        private const int ArrivalGiveToCaravan = 3;
        private const int ArrivalVisitSite = 4;
        private const int ArrivalAttackSettlement = 5;
        private const int ArrivalVisitSettlement = 6;
        private const int ArrivalVisitSiteCenter = 7;
        private const int ArrivalAttackSettlementCenter = 8;

        private const int EjectThrow = 0;
        private const int EjectLaunchToMap = 1;
        private const int EjectRelease = 2;

        private static string launchLifterActionId;
        private static string permitLifterActionId;
        private static string permitShuttleActionId;
        private static string ejectorActionId;

        private static Type lifterArrivalType;
        private static MethodInfo getOrGenerateLandingMapMethod;
        private static MethodInfo findFallbackCellMethod;
        private static MethodInfo tryLaunchLifterMethod;

        private static Type rewardLifterType;
        private static Type rewardShuttleType;
        private static FieldInfo permitCallerField;
        private static FieldInfo permitMapField;
        private static FieldInfo permitDefField;
        private static FieldInfo permitFreeField;
        private static FieldInfo rewardLifterFactionField;
        private static FieldInfo rewardShuttleFactionField;
        private static MethodInfo deliverLifterMethod;
        private static MethodInfo callShuttleMethod;

        private static PropertyInfo ejectorStoragedPawnProp;
        private static FieldInfo ejectorInnerContainerField;
        private static FieldInfo ejectorReadyField;
        private static MethodInfo quickJumpDoJumpMethod;

        [ThreadStatic]
        private static bool runningHostLifterLaunch;

        [ThreadStatic]
        private static bool runningHostPermit;

        public static string Install(Harmony harmony, bool hasDms, bool hasExosuit)
        {
            bool lifterOk = hasDms && InstallLifterSync(harmony);
            bool permitOk = hasDms && InstallPermitSync(harmony);
            bool ejectorOk = hasExosuit && InstallEjectorBaySync(harmony);
            return $"lifter={lifterOk}, permits={permitOk}, ejector={ejectorOk}";
        }

        private static bool InstallLifterSync(Harmony harmony)
        {
            lifterArrivalType = AccessTools.TypeByName("DMS.TransportersArrivalAction_LifterLanding");
            Type launchableType = AccessTools.TypeByName("DMS.CompLaunchable_Lifter");
            if (lifterArrivalType == null || launchableType == null)
                return false;

            MethodInfo arrivedMethod = AccessTools.Method(lifterArrivalType, "Arrived", new[] { typeof(List<ActiveTransporterInfo>), typeof(PlanetTile) });
            getOrGenerateLandingMapMethod = AccessTools.Method(lifterArrivalType, "GetOrGenerateLandingMap", new[] { typeof(PlanetTile) });
            findFallbackCellMethod = AccessTools.Method(lifterArrivalType, "FindFallbackCell", new[] { typeof(Map), typeof(IntVec2) });
            tryLaunchLifterMethod = AccessTools.Method(launchableType, "TryLaunchLifter", new[] { typeof(PlanetTile), typeof(TransportersArrivalAction) });

            if (arrivedMethod == null || getOrGenerateLandingMapMethod == null || findFallbackCellMethod == null || tryLaunchLifterMethod == null)
                return false;

            harmony.Patch(arrivedMethod,
                prefix: new HarmonyMethod(typeof(LifterAndPermitSync), nameof(LifterArrived_Prefix)));

            launchLifterActionId = Multiplayer.RegisterAction(
                typeof(LifterAndPermitSync),
                nameof(DmsLaunchLifterAction),
                version: 2,
                policy: ActionPolicy.None); // Landing and forming a caravan have no target object.

            if (!string.IsNullOrEmpty(launchLifterActionId))
            {
                harmony.Patch(tryLaunchLifterMethod,
                    prefix: new HarmonyMethod(typeof(LifterAndPermitSync), nameof(TryLaunchLifter_Prefix)));
            }

            return true;
        }

        private static bool LifterArrived_Prefix(List<ActiveTransporterInfo> transporters, PlanetTile tile)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return true;

            if (transporters == null || transporters.Count == 0)
                return false;

            Faction crewFaction = FindCrewFaction(transporters) ?? Faction.OfPlayer;
            Thing lookTarget = TransportersArrivalActionUtility.GetLookTarget(transporters);

            using (Multiplayer.ColonyScope(crewFaction))
            {
                var map = getOrGenerateLandingMapMethod.Invoke(null, new object[] { tile }) as Map;
                if (map == null)
                    return false;

                ThingDef ghostDef = transporters[0]?.sentTransporterDef;
                IntVec2 size = ghostDef != null ? ghostDef.Size : IntVec2.One;
                IntVec3 cell = (IntVec3)findFallbackCellMethod.Invoke(null, new object[] { map, size });

                TransportersArrivalActionUtility.RemovePawnsFromWorldPawns(transporters);
                for (int i = 0; i < transporters.Count; i++)
                {
                    DropPodUtility.MakeDropPodAt(cell, map, transporters[i], null);
                }

                Messages.Message(
                    "MessageTransportPodsArrived".Translate(),
                    lookTarget,
                    MessageTypeDefOf.TaskCompletion,
                    true);
            }

            return false;
        }

        private static Faction FindCrewFaction(List<ActiveTransporterInfo> transporters)
        {
            for (int i = 0; i < transporters.Count; i++)
            {
                ThingOwner container = transporters[i]?.innerContainer;
                if (container == null)
                    continue;

                for (int j = 0; j < container.Count; j++)
                {
                    if (container[j] is Pawn pawn && pawn.Faction != null && pawn.Faction.IsPlayer)
                        return pawn.Faction;
                }
            }

            return null;
        }

        private static bool TryLaunchLifter_Prefix(ThingComp __instance, PlanetTile destinationTile, TransportersArrivalAction arrivalAction)
        {
            if (runningHostLifterLaunch || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            if (!TryClassifyLifterArrival(arrivalAction, out int arrivalKind, out WorldObject targetWorldObject))
                return true;

            Multiplayer.RequestAction(
                launchLifterActionId,
                2,
                new object[] { __instance, destinationTile, arrivalKind, targetWorldObject },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Lifter launch rejected: " + reason);
                });
            return false;
        }

        private static bool TryClassifyLifterArrival(TransportersArrivalAction action, out int kind, out WorldObject target)
        {
            target = null;
            if (action == null)
            {
                kind = ArrivalNull;
                return true;
            }

            if (lifterArrivalType.IsInstanceOfType(action))
            {
                kind = ArrivalLifterLanding;
                return true;
            }

            if (action is TransportersArrivalAction_FormCaravan)
            {
                kind = ArrivalFormCaravan;
                return true;
            }

            if (action is TransportersArrivalAction_GiveToCaravan give)
            {
                target = AccessTools.Field(typeof(TransportersArrivalAction_GiveToCaravan), "caravan")?.GetValue(give) as WorldObject;
                kind = ArrivalGiveToCaravan;
                return target != null;
            }

            if (action is TransportersArrivalAction_VisitSite visitSite)
            {
                target = AccessTools.Field(typeof(TransportersArrivalAction_VisitSite), "site")?.GetValue(visitSite) as WorldObject;
                var mode = AccessTools.Field(typeof(TransportersArrivalAction_VisitSite), "arrivalMode")?.GetValue(visitSite) as PawnsArrivalModeDef;
                kind = mode == PawnsArrivalModeDefOf.CenterDrop ? ArrivalVisitSiteCenter : ArrivalVisitSite;
                return target != null && (mode == PawnsArrivalModeDefOf.EdgeDrop || mode == PawnsArrivalModeDefOf.CenterDrop);
            }

            if (action is TransportersArrivalAction_AttackSettlement attackSettlement)
            {
                target = AccessTools.Field(typeof(TransportersArrivalAction_AttackSettlement), "settlement")?.GetValue(attackSettlement) as WorldObject;
                var mode = AccessTools.Field(typeof(TransportersArrivalAction_AttackSettlement), "arrivalMode")?.GetValue(attackSettlement) as PawnsArrivalModeDef;
                kind = mode == PawnsArrivalModeDefOf.CenterDrop ? ArrivalAttackSettlementCenter : ArrivalAttackSettlement;
                return target != null && (mode == PawnsArrivalModeDefOf.EdgeDrop || mode == PawnsArrivalModeDefOf.CenterDrop);
            }

            if (action is TransportersArrivalAction_VisitSettlement visitSettlement)
            {
                target = AccessTools.Field(typeof(TransportersArrivalAction_VisitSettlement), "settlement")?.GetValue(visitSettlement) as WorldObject;
                kind = ArrivalVisitSettlement;
                return target != null;
            }

            kind = -1;
            return false;
        }

        private static bool DmsLaunchLifterAction(ThingComp lifterComp, PlanetTile destinationTile, int arrivalKind, WorldObject targetWorldObject)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || lifterComp?.parent == null || !lifterComp.parent.Spawned
                || !tryLaunchLifterMethod.DeclaringType.IsInstanceOfType(lifterComp))
                return false;

            if (Multiplayer.ControlRefusal(player, lifterComp.parent).Length > 0)
                return false;

            TransportersArrivalAction arrival = BuildLifterArrival(arrivalKind, targetWorldObject);
            if (arrivalKind != ArrivalNull && arrival == null)
                return false;

            using (Multiplayer.ColonyScope(lifterComp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostLifterLaunch = true;
                try
                {
                    tryLaunchLifterMethod.Invoke(lifterComp, new object[] { destinationTile, arrival });
                }
                finally
                {
                    runningHostLifterLaunch = false;
                }
            }

            return true;
        }

        private static TransportersArrivalAction BuildLifterArrival(int kind, WorldObject target)
        {
            return kind switch
            {
                ArrivalLifterLanding => Activator.CreateInstance(lifterArrivalType) as TransportersArrivalAction,
                ArrivalNull => null,
                ArrivalFormCaravan => new TransportersArrivalAction_FormCaravan(),
                ArrivalGiveToCaravan when target is Caravan caravan => new TransportersArrivalAction_GiveToCaravan(caravan),
                ArrivalVisitSite when target is Site site => new TransportersArrivalAction_VisitSite(site, PawnsArrivalModeDefOf.EdgeDrop),
                ArrivalVisitSiteCenter when target is Site site => new TransportersArrivalAction_VisitSite(site, PawnsArrivalModeDefOf.CenterDrop),
                ArrivalAttackSettlement when target is Settlement settlement => new TransportersArrivalAction_AttackSettlement(settlement, PawnsArrivalModeDefOf.EdgeDrop),
                ArrivalAttackSettlementCenter when target is Settlement settlement => new TransportersArrivalAction_AttackSettlement(settlement, PawnsArrivalModeDefOf.CenterDrop),
                ArrivalVisitSettlement when target is Settlement settlement => new TransportersArrivalAction_VisitSettlement(settlement, "MessageTransportPodsArrived"),
                _ => null
            };
        }

        private static bool InstallPermitSync(Harmony harmony)
        {
            rewardLifterType = AccessTools.TypeByName("DMS.RoyalTitlePermitWorker_RewardLifter");
            rewardShuttleType = AccessTools.TypeByName("DMS.RoyalTitlePermitWorker_RewardShuttle");

            permitCallerField = AccessTools.Field(typeof(RoyalTitlePermitWorker_Targeted), "caller");
            permitMapField = AccessTools.Field(typeof(RoyalTitlePermitWorker_Targeted), "map");
            permitDefField = AccessTools.Field(typeof(RoyalTitlePermitWorker), "def");
            permitFreeField = AccessTools.Field(typeof(RoyalTitlePermitWorker_Targeted), "free");

            bool any = false;

            if (rewardLifterType != null)
            {
                rewardLifterFactionField = AccessTools.Field(rewardLifterType, "calledFaction");
                deliverLifterMethod = AccessTools.Method(rewardLifterType, "DeliverLifter", new[] { typeof(IntVec3) });
                permitLifterActionId = Multiplayer.RegisterAction(
                    typeof(LifterAndPermitSync),
                    nameof(DmsPermitLifterAction),
                    version: 1,
                    policy: ActionPolicy.CancelNullArguments);

                if (deliverLifterMethod != null && rewardLifterFactionField != null && !string.IsNullOrEmpty(permitLifterActionId))
                {
                    harmony.Patch(deliverLifterMethod,
                        prefix: new HarmonyMethod(typeof(LifterAndPermitSync), nameof(DeliverLifter_Prefix)));
                    any = true;
                }
            }

            if (rewardShuttleType != null)
            {
                rewardShuttleFactionField = AccessTools.Field(rewardShuttleType, "calledFaction");
                callShuttleMethod = AccessTools.Method(rewardShuttleType, "CallShuttle", new[] { typeof(IntVec3) });
                permitShuttleActionId = Multiplayer.RegisterAction(
                    typeof(LifterAndPermitSync),
                    nameof(DmsPermitShuttleAction),
                    version: 1,
                    policy: ActionPolicy.CancelNullArguments);

                if (callShuttleMethod != null && rewardShuttleFactionField != null && !string.IsNullOrEmpty(permitShuttleActionId))
                {
                    harmony.Patch(callShuttleMethod,
                        prefix: new HarmonyMethod(typeof(LifterAndPermitSync), nameof(CallShuttle_Prefix)));
                    any = true;
                }
            }

            return any;
        }

        private static bool DeliverLifter_Prefix(object __instance, IntVec3 cell)
        {
            return RelayPermit(__instance, cell, rewardLifterFactionField, permitLifterActionId);
        }

        private static bool CallShuttle_Prefix(object __instance, IntVec3 landingCell)
        {
            return RelayPermit(__instance, landingCell, rewardShuttleFactionField, permitShuttleActionId);
        }

        private static bool RelayPermit(object worker, IntVec3 cell, FieldInfo factionField, string actionId)
        {
            if (runningHostPermit || !Multiplayer.InSession || Multiplayer.IsHost || worker == null)
                return true;

            var caller = permitCallerField?.GetValue(worker) as Pawn;
            var map = permitMapField?.GetValue(worker) as Map;
            var calledFaction = factionField?.GetValue(worker) as Faction;
            var permitDef = permitDefField?.GetValue(worker) as RoyalTitlePermitDef;
            bool free = permitFreeField != null && (bool)permitFreeField.GetValue(worker);

            if (caller == null || map == null || calledFaction == null || permitDef == null)
                return true;

            Multiplayer.RequestAction(
                actionId,
                1,
                new object[] { caller, map, calledFaction, permitDef, free, cell },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Permit rejected: " + reason);
                });
            return false;
        }

        private static bool DmsPermitLifterAction(Pawn caller, Map map, Faction calledFaction, RoyalTitlePermitDef permitDef, bool free, IntVec3 cell)
        {
            return ExecutePermitOnHost(rewardLifterType, rewardLifterFactionField, deliverLifterMethod, caller, map, calledFaction, permitDef, free, cell);
        }

        private static bool DmsPermitShuttleAction(Pawn caller, Map map, Faction calledFaction, RoyalTitlePermitDef permitDef, bool free, IntVec3 cell)
        {
            return ExecutePermitOnHost(rewardShuttleType, rewardShuttleFactionField, callShuttleMethod, caller, map, calledFaction, permitDef, free, cell);
        }

        // Recheck the price on the host. A second request can arrive after the free use was consumed.
        internal static void ValidatePermit(Type workerType, Pawn caller, Faction faction, RoyalTitlePermitDef def, bool free, bool caravan = false)
        {
            FactionPermit permit = caller.royalty?.GetPermit(def, faction);
            if (permit == null || def.workerClass != workerType || (caravan && !def.usableOnWorldMap))
                throw new InvalidOperationException("This permit is unavailable.");

            int last = permit.LastUsedTick;
            bool availableFree = last < 0 || Math.Max(GenTicks.TicksGame - last, 0) >= def.CooldownTicks;
            if (free != availableFree || (!free && (def.royalAid == null || caller.royalty.GetFavor(faction) < def.royalAid.favorCost)))
                throw new InvalidOperationException("Permit cooldown or favor has changed. Select the permit again.");
        }

        internal static void ValidateLanding(RoyalTitlePermitWorker_Targeted worker, Pawn caller, Map map,
            Faction faction, RoyalTitlePermitDef def, IntVec3 cell)
        {
            // ValidateTarget handles LOS and footprint. The UI applies RangeClamped separately.
            float range = Mathf.Min(def.royalAid.targetingRange, map.weatherManager.CurWeatherMaxRangeCap);
            if (map.generatorDef?.isUnderground == true || faction.HostileTo(Faction.OfPlayer)
                || (range > 0f && cell.DistanceTo(caller.Position) > range)
                || !worker.ValidateTarget(cell, false))
                throw new InvalidOperationException("The selected landing site is no longer available.");
        }

        private static bool ExecutePermitOnHost(
            Type workerType,
            FieldInfo factionField,
            MethodInfo invokeMethod,
            Pawn caller,
            Map map,
            Faction calledFaction,
            RoyalTitlePermitDef permitDef,
            bool free,
            IntVec3 cell)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || caller == null || map == null || calledFaction == null || permitDef == null)
                return false;

            if (!caller.Spawned || caller.Map != map || !cell.InBounds(map))
                return false;

            if (Multiplayer.ControlRefusal(player, caller).Length > 0)
                return false;

            object worker = Activator.CreateInstance(workerType);
            permitCallerField.SetValue(worker, caller);
            permitMapField.SetValue(worker, map);
            permitDefField.SetValue(worker, permitDef);
            permitFreeField.SetValue(worker, free);
            factionField.SetValue(worker, calledFaction);

            using (Multiplayer.ColonyScope(caller.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                ValidatePermit(workerType, caller, calledFaction, permitDef, free);
                ValidateLanding((RoyalTitlePermitWorker_Targeted)worker, caller, map, calledFaction, permitDef, cell);
                runningHostPermit = true;
                try
                {
                    invokeMethod.Invoke(worker, new object[] { cell });
                }
                finally
                {
                    runningHostPermit = false;
                }
            }

            return true;
        }

        private static bool InstallEjectorBaySync(Harmony harmony)
        {
            Type bayType = AccessTools.TypeByName("Exosuit.Building_EjectorBay");
            Type quickJumpType = AccessTools.TypeByName("Exosuit.WG_AbilityVerb_QuickJump");
            if (bayType == null || quickJumpType == null)
                return false;

            ejectorStoragedPawnProp = AccessTools.Property(bayType, "StoragedPawn");
            ejectorInnerContainerField = AccessTools.Field(bayType, "innerContainer");
            ejectorReadyField = AccessTools.Field(bayType, "ReadyToEject");
            quickJumpDoJumpMethod = AccessTools.Method(
                quickJumpType,
                "DoJump",
                new[] { typeof(Pawn), typeof(Map), typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(bool), typeof(bool) });

            MethodInfo getGizmos = AccessTools.Method(bayType, "GetGizmos", Type.EmptyTypes);
            if (ejectorStoragedPawnProp == null || ejectorInnerContainerField == null || ejectorReadyField == null || quickJumpDoJumpMethod == null || getGizmos == null)
                return false;

            ejectorActionId = Multiplayer.RegisterAction(
                typeof(LifterAndPermitSync),
                nameof(ExosuitEjectorAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(ejectorActionId))
                return false;

            harmony.Patch(getGizmos,
                postfix: new HarmonyMethod(typeof(LifterAndPermitSync), nameof(EjectorBay_GetGizmos_Postfix)));
            return true;
        }

        private static void EjectorBay_GetGizmos_Postfix(Building __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!Multiplayer.InSession || __instance == null || __result == null)
                return;

            string throwLabel = "Throw".Translate();
            string launchLabel = "Launch to map".Translate();
            string releaseLabel = "Release".Translate();

            var wrapped = new List<Gizmo>();
            foreach (Gizmo gizmo in __result)
            {
                if (gizmo is Command_Target targetCmd && targetCmd.defaultLabel == throwLabel)
                {
                    targetCmd.action = target => HandleEjectorCommand(__instance, EjectThrow, target);
                }
                else if (gizmo is Command_Action actionCmd)
                {
                    if (actionCmd.defaultLabel == launchLabel)
                        actionCmd.action = () => HandleEjectorCommand(__instance, EjectLaunchToMap, LocalTargetInfo.Invalid);
                    else if (actionCmd.defaultLabel == releaseLabel)
                        actionCmd.action = () => HandleEjectorCommand(__instance, EjectRelease, LocalTargetInfo.Invalid);
                }

                wrapped.Add(gizmo);
            }

            __result = wrapped;
        }

        private static void HandleEjectorCommand(Building bay, int mode, LocalTargetInfo target)
        {
            if (Multiplayer.IsHost)
            {
                ExecuteEjector(bay, mode, target);
                return;
            }

            Multiplayer.RequestAction(
                ejectorActionId,
                1,
                new object[] { bay, mode, target },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Ejector bay action rejected: " + reason);
                });
        }

        private static bool ExosuitEjectorAction(Building bay, int mode, LocalTargetInfo target)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || bay == null || !bay.Spawned || bay.Map == null)
                return false;

            if (Multiplayer.ControlRefusal(player, bay).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(bay.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                return ExecuteEjector(bay, mode, target);
            }
        }

        private static bool ExecuteEjector(Building bay, int mode, LocalTargetInfo target)
        {
            if (!ejectorStoragedPawnProp.DeclaringType.IsInstanceOfType(bay)
                || (mode != EjectThrow && mode != EjectLaunchToMap && mode != EjectRelease))
                return false;

            var pawn = ejectorStoragedPawnProp.GetValue(bay) as Pawn;
            var container = ejectorInnerContainerField.GetValue(bay) as ThingOwner;
            Map map = bay.Map;
            if (pawn == null || container == null || map == null)
                return false;
            if (mode == EjectThrow && (!target.IsValid || !target.Cell.InBounds(map)
                || (target.HasThing && target.Thing.Map != map)))
                return false;

            // ThingOwner removes the pawn only after a successful spawn.
            if (!container.TryDrop(pawn, bay.Position, map, ThingPlaceMode.Direct, out _))
                return false;
            if (mode == EjectRelease)
                return true;

            ejectorReadyField.SetValue(bay, true);

            int destZ = Math.Min(pawn.Position.z + 25, map.Size.z - 1);
            var fallback = new LocalTargetInfo(new IntVec3(pawn.Position.x, pawn.Position.y, destZ));
            bool isLanding = mode == EjectLaunchToMap;
            LocalTargetInfo actionTarget = isLanding ? fallback : target;

            quickJumpDoJumpMethod.Invoke(null, new object[] { pawn, map, actionTarget, fallback, isLanding, isLanding });
            return true;
        }
    }
}
