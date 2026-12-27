using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_WH40k
{
    internal static class AssaultPodAndAircraftSync
    {
        private const float HostFallbackSeconds = 90f;
        private const float PodSpreadRadius = 16f;

        private const int AircraftLand = 0;
        private const int AircraftLandOrigin = 1;
        private const int AircraftSortie = 2;
        private const int AircraftRam = 3;
        private const int AircraftFormCaravan = 4;
        private const int AircraftGiveToCaravan = 5;

        private static readonly ConditionalWeakTable<object, PendingMeta> DropMeta = new ConditionalWeakTable<object, PendingMeta>();

        private sealed class PendingMeta
        {
            public float FirstSeenAt;
            public bool Submitted;
            public string Ticket;
            public float RetryAt;

            public bool TryConsume(string ticket, float now, bool automaticFallback)
            {
                if (string.IsNullOrEmpty(ticket) || Ticket != ticket
                    || (automaticFallback && now - FirstSeenAt >= HostFallbackSeconds))
                    return false;
                Ticket = null;
                return true;
            }
        }

        private static string dropTicketActionId;

        // A replica may recreate the pending object. A delayed click must still
        // refer to the exact host queue entry that issued the ticket.
        private static string CargoKey(List<ActiveTransporterInfo> pods)
        {
            var ids = new List<int>();
            if (pods != null)
                foreach (var pod in pods)
                    if (pod?.innerContainer != null)
                        foreach (Thing thing in pod.innerContainer)
                            ids.Add(thing.thingIDNumber);
            ids.Sort();
            return string.Join(",", ids);
        }

        private static string assaultPodDropActionId;
        private static string launchAssaultPodActionId;
        private static string aircraftHopActionId;
        private static string aircraftWorldLaunchActionId;

        private static Type dropsCompType;
        private static FieldInfo dropsPendingField;
        private static FieldInfo pendingMapField;
        private static FieldInfo pendingPodsField;
        private static MethodInfo dropsDropMethod;
        private static MethodInfo dropsIsDropCellMethod;
        private static MethodInfo dropsTargetParamsMethod;

        private static Type assaultPodLaunchableType;
        private static MethodInfo targetBlockReasonMethod;
        private static Type assaultPodArrivalType;

        private static Type aircraftLaunchUtilityType;
        private static MethodInfo tryHopMethod;
        private static MethodInfo tryLaunchToWorldMethod;
        private static Type vehicleArrivalActionType;
        private static Type vehicleSortieModeType;
        private static Type aircraftLandType;
        private static Type aircraftSortieType;
        private static Type aircraftRamType;

        [ThreadStatic]
        private static bool runningHostHop;

        [ThreadStatic]
        private static bool runningHostWorldLaunch;

        public static string Install(Harmony harmony)
        {
            bool dropsOk = InstallAssaultPodDrops(harmony);
            bool podLaunchOk = InstallAssaultPodLaunch(harmony);
            bool aircraftOk = InstallAircraftSync(harmony);
            bool missionsOk = AircraftMissionSync.Install(harmony);
            return $"podDrops={dropsOk}, podLaunch={podLaunchOk}, aircraft={aircraftOk}, missions={missionsOk}";
        }

        private static bool InstallAssaultPodDrops(Harmony harmony)
        {
            dropsCompType = AccessTools.TypeByName("MIM40kFactions.GameComponent_AssaultPodDrops");
            Type pendingType = dropsCompType?.GetNestedType("PendingDrop", BindingFlags.NonPublic | BindingFlags.Public);
            if (dropsCompType == null || pendingType == null)
                return false;

            dropsPendingField = AccessTools.Field(dropsCompType, "pending");
            pendingMapField = AccessTools.Field(pendingType, "map");
            pendingPodsField = AccessTools.Field(pendingType, "pods");
            dropsDropMethod = AccessTools.Method(dropsCompType, "Drop", new[] { pendingType, typeof(IntVec3) });
            dropsIsDropCellMethod = AccessTools.Method(dropsCompType, "IsDropCell", new[] { typeof(IntVec3), typeof(Map) });
            dropsTargetParamsMethod = AccessTools.Method(dropsCompType, "TargetParameters", Type.EmptyTypes);
            MethodInfo enqueue = AccessTools.Method(dropsCompType, "Enqueue", new[] { typeof(Map), typeof(List<ActiveTransporterInfo>) });
            MethodInfo updateMethod = AccessTools.Method(dropsCompType, "GameComponentUpdate", Type.EmptyTypes);

            if (dropsPendingField == null || pendingMapField == null || pendingPodsField == null
                || dropsDropMethod == null || dropsIsDropCellMethod == null || dropsTargetParamsMethod == null || updateMethod == null || enqueue == null)
            {
                return false;
            }

            dropTicketActionId = Multiplayer.RegisterAction(
                typeof(AssaultPodAndAircraftSync),
                nameof(Wh40kDropTicket),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            assaultPodDropActionId = Multiplayer.RegisterAction(
                typeof(AssaultPodAndAircraftSync),
                nameof(Wh40kAssaultPodDropAction),
                version: 2,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(assaultPodDropActionId) || Startup.IsRefused(assaultPodDropActionId)
                || string.IsNullOrEmpty(dropTicketActionId) || Startup.IsRefused(dropTicketActionId))
                return false;

            harmony.Patch(enqueue,
                transpiler: new HarmonyMethod(typeof(AssaultPodAndAircraftSync), nameof(Enqueue_Transpiler)));
            harmony.Patch(updateMethod,
                prefix: new HarmonyMethod(typeof(AssaultPodAndAircraftSync), nameof(DropsUpdate_Prefix)));
            return true;
        }

        // MIM pauses once on arrival, before its first GameComponentUpdate.
        private static IEnumerable<CodeInstruction> Enqueue_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo pause = AccessTools.Method(typeof(TickManager), nameof(TickManager.Pause), Type.EmptyTypes);
            MethodInfo replacement = AccessTools.Method(typeof(AssaultPodAndAircraftSync), nameof(PauseOutsideMultiplayer));
            bool replaced = false;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(pause))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                    replaced = true;
                }
                yield return instruction;
            }
            if (!replaced)
                Log.Warning("[MPCompat_WH40k] No pause call found in assault pod Enqueue.");
        }

        private static void PauseOutsideMultiplayer(TickManager manager)
        {
            if (!Multiplayer.InSession)
                manager.Pause();
        }

        private static bool DropsUpdate_Prefix(GameComponent __instance)
        {
            if (!Multiplayer.InSession || __instance == null)
                return true;

            if (!(dropsPendingField.GetValue(__instance) is IList pending) || pending.Count == 0)
                return false;

            object drop = pending[0];
            var dropMap = pendingMapField.GetValue(drop) as Map;
            var pods = pendingPodsField.GetValue(drop) as List<ActiveTransporterInfo>;
            if (dropMap == null || !Find.Maps.Contains(dropMap))
                return Multiplayer.IsHost;

            Faction ownerFaction = FindPodFaction(pods) ?? dropMap.ParentFaction;
            PendingMeta meta = DropMeta.GetValue(drop, _ => new PendingMeta { FirstSeenAt = Time.realtimeSinceStartup });

            if (Multiplayer.IsHost)
            {
                HandleHostPendingDrop(__instance, drop, dropMap, pods, ownerFaction, meta);
                return false;
            }

            HandleClientPendingDrop(drop, dropMap, pods, meta);
            return false;
        }

        private static void HandleHostPendingDrop(
            GameComponent comp,
            object drop,
            Map dropMap,
            List<ActiveTransporterInfo> pods,
            Faction ownerFaction,
            PendingMeta meta)
        {
            bool localHostOwns = !Application.isBatchMode && CanPlayerDrop(Multiplayer.LocalPlayer, pods, ownerFaction);
            if (localHostOwns)
            {
                if (!Find.Targeter.IsTargeting)
                {
                    StartDropTargeting(drop, dropMap, cell =>
                    {
                        using (Multiplayer.ColonyScope(ownerFaction))
                        {
                            dropsDropMethod.Invoke(comp, new object[] { drop, cell });
                        }
                    });
                }
                return;
            }

            if (Time.realtimeSinceStartup - meta.FirstSeenAt < HostFallbackSeconds)
                return;

            IntVec3 fallback = DropCellFinder.TryFindDropSpotNear(dropMap.Center, dropMap, out IntVec3 near, false, false)
                ? near
                : DropCellFinder.RandomDropSpot(dropMap);

            using (Multiplayer.ColonyScope(ownerFaction))
            {
                dropsDropMethod.Invoke(comp, new object[] { drop, fallback });
            }
        }

        private static void HandleClientPendingDrop(
            object drop,
            Map dropMap,
            List<ActiveTransporterInfo> pods,
            PendingMeta meta)
        {
            if (meta.Submitted || !CanPlayerDrop(Multiplayer.LocalPlayer, pods, dropMap.ParentFaction))
                return;

            if (Find.Targeter.IsTargeting)
                return;

            if (string.IsNullOrEmpty(meta.Ticket))
            {
                if (Time.realtimeSinceStartup < meta.RetryAt)
                    return;
                meta.RetryAt = Time.realtimeSinceStartup + 3f;
                Multiplayer.RequestAction(dropTicketActionId, 1, new object[] { dropMap, CargoKey(pods) },
                    (status, result, _) =>
                    {
                        if (status == ActionStatus.Completed)
                            meta.Ticket = result as string;
                    });
                return;
            }

            string ticket = meta.Ticket;
            StartDropTargeting(drop, dropMap, cell =>
            {
                meta.Submitted = true;
                Multiplayer.RequestAction(
                    assaultPodDropActionId,
                    2,
                    new object[] { dropMap, cell, ticket },
                    (status, result, reason) =>
                    {
                        if (status != ActionStatus.Completed || result is not true)
                        {
                            meta.Submitted = false;
                            meta.Ticket = null;
                            Log.Warning("[MPCompat_WH40k] Assault pod drop rejected: " + (string.IsNullOrEmpty(reason) ? "Select a valid drop site." : reason));
                        }
                    });
            });
        }

        private static void StartDropTargeting(object drop, Map map, Action<IntVec3> onPicked)
        {
            if (Find.CurrentMap != map)
                Current.Game.CurrentMap = map;
            CameraJumper.TryHideWorld();

            var parms = (TargetingParameters)dropsTargetParamsMethod.Invoke(null, null);
            Find.Targeter.BeginTargeting(
                parms,
                target =>
                {
                    if (ReferenceEquals(CurrentDrop(map), drop))
                        onPicked(target.Cell);
                },
                target => GenDraw.DrawRadiusRing(target.Cell, PodSpreadRadius),
                target => Find.CurrentMap == map && (bool)dropsIsDropCellMethod.Invoke(null, new object[] { target.Cell, map }),
                null,
                null,
                CompLaunchable.TargeterMouseAttachment,
                true,
                _ => Widgets.MouseAttachedLabel("MIM_AssaultPod_DropHere".Translate()),
                _ =>
                {
                    // This callback belongs only to our targeter, never another command.
                    if (!ReferenceEquals(CurrentDrop(map), drop))
                        Find.Targeter.StopTargeting();
                });
        }

        private static object CurrentDrop(Map map)
        {
            GameComponent comp = Current.Game?.GetComponent(dropsCompType);
            if (comp == null || dropsPendingField.GetValue(comp) is not IList pending || pending.Count == 0)
                return null;
            object drop = pending[0];
            return ReferenceEquals(pendingMapField.GetValue(drop), map) ? drop : null;
        }

        private static string Wh40kDropTicket(Map map, string cargo)
        {
            object drop = CurrentDrop(map);
            if (drop == null || !Find.Maps.Contains(map))
                return string.Empty;
            var pods = pendingPodsField.GetValue(drop) as List<ActiveTransporterInfo>;
            if (cargo != CargoKey(pods) || !CanPlayerDrop(Multiplayer.CurrentPlayer, pods, map.ParentFaction))
                return string.Empty;

            var meta = DropMeta.GetValue(drop, _ => new PendingMeta { FirstSeenAt = Time.realtimeSinceStartup });
            return meta.Ticket ??= Guid.NewGuid().ToString("N");
        }

        private static bool Wh40kAssaultPodDropAction(Map map, IntVec3 center, string ticket)
        {
            int player = Multiplayer.CurrentPlayer;
            object match = CurrentDrop(map);
            if (match == null || !Find.Maps.Contains(map) || !DropMeta.TryGetValue(match, out var meta))
                return false;

            GameComponent comp = Current.Game.GetComponent(dropsCompType);
            var pods = pendingPodsField.GetValue(match) as List<ActiveTransporterInfo>;
            Faction ownerFaction = FindPodFaction(pods) ?? map.ParentFaction;
            if (!CanPlayerDrop(player, pods, ownerFaction))
                return false;

            if (!(bool)dropsIsDropCellMethod.Invoke(null, new object[] { center, map }))
                return false;

            using (Multiplayer.ColonyScope(ownerFaction))
            using (Multiplayer.MessagesFor(player))
            {
                bool automaticFallback = Application.isBatchMode || !CanPlayerDrop(Multiplayer.LocalPlayer, pods, ownerFaction);
                if (!meta.TryConsume(ticket, Time.realtimeSinceStartup, automaticFallback))
                    return false;
                dropsDropMethod.Invoke(comp, new object[] { match, center });
            }

            return true;
        }

        private static Faction FindPodFaction(List<ActiveTransporterInfo> pods)
        {
            if (pods == null)
                return null;

            for (int i = 0; i < pods.Count; i++)
            {
                ThingOwner container = pods[i]?.innerContainer;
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

        private static bool CanPlayerDrop(int player, List<ActiveTransporterInfo> pods, Faction fallbackFaction)
        {
            if (Startup.IsSpectator(player))
                return false;

            if (pods != null)
            {
                for (int i = 0; i < pods.Count; i++)
                {
                    ThingOwner container = pods[i]?.innerContainer;
                    if (container == null)
                        continue;

                    for (int j = 0; j < container.Count; j++)
                    {
                        if (container[j] is Pawn pawn && pawn.Faction != null && pawn.Faction.IsPlayer)
                            return Multiplayer.CanControl(player, pawn);
                    }
                }
            }

            // The local view and host action both run in the acting player's faction.
            // MpPlayer.Colony is a settlement group ID, not a faction load ID.
            return fallbackFaction != null && fallbackFaction.IsPlayer
                && fallbackFaction == Faction.OfPlayerSilentFail;
        }

        private static bool InstallAssaultPodLaunch(Harmony harmony)
        {
            assaultPodLaunchableType = AccessTools.TypeByName("MIM40kFactions.CompAssaultPodLaunchable");
            assaultPodArrivalType = AccessTools.TypeByName("MIM40kFactions.TransportersArrivalAction_AssaultPodDrop");
            if (assaultPodLaunchableType == null || assaultPodArrivalType == null)
                return false;

            MethodInfo choseTarget = AccessTools.Method(assaultPodLaunchableType, "ChoseTarget", new[] { typeof(GlobalTargetInfo) });
            targetBlockReasonMethod = AccessTools.Method(assaultPodLaunchableType, "TargetBlockReason");
            if (choseTarget == null || targetBlockReasonMethod == null)
                return false;

            launchAssaultPodActionId = Multiplayer.RegisterAction(
                typeof(AssaultPodAndAircraftSync),
                nameof(Wh40kLaunchAssaultPodAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(launchAssaultPodActionId))
                return false;

            harmony.Patch(choseTarget,
                prefix: new HarmonyMethod(typeof(AssaultPodAndAircraftSync), nameof(AssaultPodChoseTarget_Prefix)));
            return true;
        }

        private static bool AssaultPodChoseTarget_Prefix(ThingComp __instance, GlobalTargetInfo target, ref bool __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            object[] args = new object[] { target, null };
            string reason = targetBlockReasonMethod.Invoke(__instance, args) as string;
            if (reason != null)
            {
                Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                __result = false;
                return false;
            }

            var mapParent = args[1] as WorldObject;
            if (mapParent == null)
            {
                __result = false;
                return false;
            }

            Multiplayer.RequestAction(
                launchAssaultPodActionId,
                1,
                new object[] { __instance, target.Tile, mapParent },
                (status, _, failReason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_WH40k] Assault pod launch rejected: " + failReason);
                });

            __result = true;
            return false;
        }

        private static bool Wh40kLaunchAssaultPodAction(ThingComp podComp, PlanetTile destTile, WorldObject mapParent)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || podComp?.parent == null || !(mapParent is MapParent mp))
                return false;

            if (Multiplayer.ControlRefusal(player, podComp.parent).Length > 0)
                return false;

            if (!assaultPodLaunchableType.IsInstanceOfType(podComp) || !(podComp is CompLaunchable launchable)
                || !podComp.parent.Spawned || mp.Destroyed || mp.Tile != destTile)
                return false;

            using (Multiplayer.ColonyScope(podComp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                object[] args = { new GlobalTargetInfo(destTile), null };
                if (targetBlockReasonMethod.Invoke(podComp, args) != null || !ReferenceEquals(args[1], mp))
                    return false;

                if (!(Activator.CreateInstance(assaultPodArrivalType, mp) is TransportersArrivalAction arrival))
                    return false;
                launchable.TryLaunch(destTile, arrival);
            }

            return true;
        }

        private static bool InstallAircraftSync(Harmony harmony)
        {
            aircraftLaunchUtilityType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.AircraftLaunchUtility");
            vehicleArrivalActionType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleArrivalAction");
            vehicleSortieModeType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleSortieMode");
            aircraftLandType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.TransportersArrivalAction_AircraftLand");
            aircraftSortieType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.TransportersArrivalAction_AircraftSortie");
            aircraftRamType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.TransportersArrivalAction_AircraftRam");

            if (aircraftLaunchUtilityType == null || vehicleArrivalActionType == null)
                return false;

            tryHopMethod = AccessTools.Method(
                aircraftLaunchUtilityType,
                "TryHop",
                new[] { typeof(Pawn), typeof(IntVec3), typeof(string).MakeByRefType(), vehicleArrivalActionType, typeof(IntVec3) });

            tryLaunchToWorldMethod = AccessTools.Method(
                aircraftLaunchUtilityType,
                "TryLaunchToWorld",
                new[] { typeof(Pawn), typeof(PlanetTile), typeof(TransportersArrivalAction), typeof(string).MakeByRefType() });

            bool any = false;

            if (tryHopMethod != null)
            {
                aircraftHopActionId = Multiplayer.RegisterAction(
                    typeof(AssaultPodAndAircraftSync),
                    nameof(Wh40kAircraftHopAction),
                    version: 1,
                    policy: ActionPolicy.CancelNullArguments);

                if (!string.IsNullOrEmpty(aircraftHopActionId))
                {
                    harmony.Patch(tryHopMethod,
                        prefix: new HarmonyMethod(typeof(AssaultPodAndAircraftSync), nameof(TryHop_Prefix)));
                    any = true;
                }
            }

            if (tryLaunchToWorldMethod != null)
            {
                aircraftWorldLaunchActionId = Multiplayer.RegisterAction(
                    typeof(AssaultPodAndAircraftSync),
                    nameof(Wh40kAircraftWorldLaunchAction),
                    version: 1,
                    policy: ActionPolicy.None); // Forming a caravan has no target object.

                if (!string.IsNullOrEmpty(aircraftWorldLaunchActionId))
                {
                    harmony.Patch(tryLaunchToWorldMethod,
                        prefix: new HarmonyMethod(typeof(AssaultPodAndAircraftSync), nameof(TryLaunchToWorld_Prefix)));
                    any = true;
                }
            }

            return any;
        }

        private static bool TryHop_Prefix(Pawn vehicle, IntVec3 destination, ref string reason, object arrival, IntVec3 workSite, ref bool __result)
        {
            if (runningHostHop || !Multiplayer.InSession || Multiplayer.IsHost || vehicle == null)
                return true;

            int arrivalInt = Convert.ToInt32(arrival);
            Multiplayer.RequestAction(
                aircraftHopActionId,
                1,
                new object[] { vehicle, destination, arrivalInt, workSite },
                (status, _, failReason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_WH40k] Aircraft hop rejected: " + failReason);
                });

            reason = null;
            __result = true;
            return false;
        }

        private static bool Wh40kAircraftHopAction(Pawn vehicle, IntVec3 destination, int arrivalActionInt, IntVec3 workSite)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || vehicle == null || !vehicle.Spawned)
                return false;

            if (Multiplayer.ControlRefusal(player, vehicle).Length > 0)
                return false;

            object arrival = Enum.ToObject(vehicleArrivalActionType, arrivalActionInt);
            object[] args = new object[] { vehicle, destination, null, arrival, workSite };

            using (Multiplayer.ColonyScope(vehicle.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostHop = true;
                try
                {
                    return (bool)tryHopMethod.Invoke(null, args);
                }
                finally
                {
                    runningHostHop = false;
                }
            }
        }

        private static bool TryLaunchToWorld_Prefix(Pawn vehicle, PlanetTile destination, TransportersArrivalAction arrivalAction, ref string reason, ref bool __result)
        {
            if (runningHostWorldLaunch || !Multiplayer.InSession || Multiplayer.IsHost || vehicle == null)
                return true;

            if (!TryPackAircraftArrival(arrivalAction, out int kind, out WorldObject wo, out IntVec3 cellA, out IntVec3 cellB, out int rotInt, out int modeInt))
                return true;

            Multiplayer.RequestAction(
                aircraftWorldLaunchActionId,
                1,
                new object[] { vehicle, destination, kind, wo, cellA, cellB, rotInt, modeInt },
                (status, _, failReason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_WH40k] Aircraft world launch rejected: " + failReason);
                });

            reason = null;
            __result = true;
            return false;
        }

        private static bool TryPackAircraftArrival(
            TransportersArrivalAction action,
            out int kind,
            out WorldObject wo,
            out IntVec3 cellA,
            out IntVec3 cellB,
            out int rotInt,
            out int modeInt)
        {
            wo = null;
            cellA = IntVec3.Invalid;
            cellB = IntVec3.Invalid;
            rotInt = 0;
            modeInt = 0;

            if (action == null)
            {
                kind = -1;
                return false;
            }

            if (aircraftLandType != null && aircraftLandType.IsInstanceOfType(action))
            {
                wo = AccessTools.Field(aircraftLandType, "mapParent")?.GetValue(action) as WorldObject;
                cellA = (IntVec3)(AccessTools.Field(aircraftLandType, "center")?.GetValue(action) ?? IntVec3.Invalid);
                var rot = (Rot4)(AccessTools.Field(aircraftLandType, "rotation")?.GetValue(action) ?? Rot4.North);
                rotInt = rot.AsInt;
                kind = cellA.IsValid ? AircraftLand : AircraftLandOrigin;
                return wo != null;
            }

            if (aircraftSortieType != null && aircraftSortieType.IsInstanceOfType(action))
            {
                wo = AccessTools.Field(aircraftSortieType, "mapParent")?.GetValue(action) as WorldObject;
                cellA = (IntVec3)(AccessTools.Field(aircraftSortieType, "start")?.GetValue(action) ?? IntVec3.Invalid);
                cellB = (IntVec3)(AccessTools.Field(aircraftSortieType, "end")?.GetValue(action) ?? IntVec3.Invalid);
                object mode = AccessTools.Field(aircraftSortieType, "mode")?.GetValue(action);
                modeInt = mode != null ? Convert.ToInt32(mode) : 0;
                kind = AircraftSortie;
                return wo != null;
            }

            if (aircraftRamType != null && aircraftRamType.IsInstanceOfType(action))
            {
                wo = AccessTools.Field(aircraftRamType, "mapParent")?.GetValue(action) as WorldObject;
                cellA = (IntVec3)(AccessTools.Field(aircraftRamType, "center")?.GetValue(action) ?? IntVec3.Invalid);
                var rot = (Rot4)(AccessTools.Field(aircraftRamType, "rot")?.GetValue(action) ?? Rot4.North);
                rotInt = rot.AsInt;
                kind = AircraftRam;
                return wo != null;
            }

            if (action is TransportersArrivalAction_FormCaravan)
            {
                kind = AircraftFormCaravan;
                return true;
            }

            if (action is TransportersArrivalAction_GiveToCaravan give)
            {
                wo = AccessTools.Field(typeof(TransportersArrivalAction_GiveToCaravan), "caravan")?.GetValue(give) as WorldObject;
                kind = AircraftGiveToCaravan;
                return wo != null;
            }

            kind = -1;
            return false;
        }

        private static bool Wh40kAircraftWorldLaunchAction(
            Pawn vehicle,
            PlanetTile destination,
            int arrivalKind,
            WorldObject targetWorldObject,
            IntVec3 cellA,
            IntVec3 cellB,
            int rotInt,
            int sortieModeInt)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || vehicle == null || !vehicle.Spawned)
                return false;

            if (Multiplayer.ControlRefusal(player, vehicle).Length > 0)
                return false;

            TransportersArrivalAction arrival = BuildAircraftArrival(vehicle, arrivalKind, targetWorldObject, cellA, cellB, rotInt, sortieModeInt);
            if (arrival == null)
                return false;

            object[] args = new object[] { vehicle, destination, arrival, null };

            using (Multiplayer.ColonyScope(vehicle.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostWorldLaunch = true;
                try
                {
                    return (bool)tryLaunchToWorldMethod.Invoke(null, args);
                }
                finally
                {
                    runningHostWorldLaunch = false;
                }
            }
        }

        private static TransportersArrivalAction BuildAircraftArrival(
            Pawn vehicle,
            int kind,
            WorldObject wo,
            IntVec3 cellA,
            IntVec3 cellB,
            int rotInt,
            int modeInt)
        {
            var rot = new Rot4(rotInt);
            switch (kind)
            {
                case AircraftLand when aircraftLandType != null && wo is MapParent mp:
                    return Activator.CreateInstance(aircraftLandType, mp, cellA, rot) as TransportersArrivalAction;
                case AircraftLandOrigin when aircraftLandType != null && wo is MapParent mpOrigin:
                    return Activator.CreateInstance(aircraftLandType, mpOrigin, rot, vehicle.Tile) as TransportersArrivalAction;
                case AircraftSortie when aircraftSortieType != null && vehicleSortieModeType != null && wo is MapParent mpSortie:
                    object mode = Enum.ToObject(vehicleSortieModeType, modeInt);
                    return Activator.CreateInstance(aircraftSortieType, mpSortie, cellA, cellB, mode) as TransportersArrivalAction;
                case AircraftRam when aircraftRamType != null && wo is MapParent mpRam:
                    return Activator.CreateInstance(aircraftRamType, mpRam, cellA, rot) as TransportersArrivalAction;
                case AircraftFormCaravan:
                    return new TransportersArrivalAction_FormCaravan("MessageShuttleArrived");
                case AircraftGiveToCaravan when wo is Caravan caravan:
                    return new TransportersArrivalAction_GiveToCaravan(caravan);
                default:
                    return null;
            }
        }
    }
}
