using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WH40k
{
    // Local map attacks bypass TryHop. In-flight changes replace arrivalAction
    // directly, bypassing TryLaunchToWorld. Never relay an order already on the host.
    internal static class AircraftMissionSync
    {
        private const string Namespace = "MIM40kFactions.VehiclePawn.";
        private const int Ram = -1;
        private static string groundActionId;
        private static string flightActionId;
        private static Type modeType, sortieArrival, ramArrival;
        private static MethodInfo startSortie, startRam, beginSortie, beginRam;
        private static MethodInfo aircraftOf, sortieOf, ramOf, sortieBlock, ramBlock;
        private static MethodInfo inFlightBlock, lineBlock, impactBlock;
        private static FieldInfo flightDef;

        internal static bool Install(Harmony harmony)
        {
            var sortie = AccessTools.TypeByName(Namespace + "AircraftSortieUtility");
            var ram = AccessTools.TypeByName(Namespace + "AircraftRamUtility");
            var targeting = AccessTools.TypeByName(Namespace + "VehicleSortieTargeting");
            var sortieCommands = AccessTools.TypeByName(Namespace + "AircraftSortieCommands");
            var ramCommands = AccessTools.TypeByName(Namespace + "AircraftRamCommands");
            var defs = AccessTools.TypeByName(Namespace + "VehicleFlightDefOf");
            modeType = AccessTools.TypeByName(Namespace + "VehicleSortieMode");
            sortieArrival = AccessTools.TypeByName(Namespace + "TransportersArrivalAction_AircraftSortie");
            ramArrival = AccessTools.TypeByName(Namespace + "TransportersArrivalAction_AircraftRam");
            if (sortie == null || ram == null || targeting == null || sortieCommands == null
                || ramCommands == null || defs == null || modeType == null || sortieArrival == null || ramArrival == null)
                return false;

            flightDef = AccessTools.Field(defs, "MIM_TravellingAircraft");
            startSortie = AccessTools.Method(sortie, "TryStartSortie");
            startRam = AccessTools.Method(ram, "TryStartRam");
            var orderSortie = AccessTools.Method(sortieCommands, "OrderFlight");
            var orderRam = AccessTools.Method(ramCommands, "OrderFlight");
            beginSortie = AccessTools.Method(targeting, "BeginTargeting");
            beginRam = AccessTools.Method(ramCommands, "BeginTargeting");
            aircraftOf = AccessTools.Method(sortieCommands, "AircraftOf");
            sortieOf = AccessTools.Method(sortie, "SortieOf");
            ramOf = AccessTools.Method(ram, "RamOf");
            sortieBlock = AccessTools.Method(sortieCommands, "FlightBlockReason");
            ramBlock = AccessTools.Method(ramCommands, "FlightBlockReason");
            inFlightBlock = AccessTools.Method(sortie, "InFlightBlockReason");
            lineBlock = AccessTools.Method(targeting, "LineBlockReason");
            impactBlock = AccessTools.Method(ram, "ImpactBlockReason", new[] { typeof(Pawn), typeof(Map), typeof(IntVec3), typeof(Rot4) });
            if (flightDef == null || startSortie == null || startRam == null || orderSortie == null
                || orderRam == null || beginSortie == null || beginRam == null || aircraftOf == null
                || sortieOf == null || ramOf == null || sortieBlock == null || ramBlock == null
                || inFlightBlock == null || lineBlock == null || impactBlock == null)
                return false;

            groundActionId = Multiplayer.RegisterAction(typeof(AircraftMissionSync), nameof(GroundAttack), 1, ActionPolicy.CancelNullArguments);
            flightActionId = Multiplayer.RegisterAction(typeof(AircraftMissionSync), nameof(ChangeFlight), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(groundActionId) || Startup.IsRefused(groundActionId)
                || string.IsNullOrEmpty(flightActionId) || Startup.IsRefused(flightActionId))
                return false;

            harmony.Patch(startSortie, prefix: new HarmonyMethod(typeof(AircraftMissionSync), nameof(SortiePrefix)));
            harmony.Patch(startRam, prefix: new HarmonyMethod(typeof(AircraftMissionSync), nameof(RamPrefix)));
            harmony.Patch(orderSortie, prefix: new HarmonyMethod(typeof(AircraftMissionSync), nameof(FlightSortiePrefix)));
            harmony.Patch(orderRam, prefix: new HarmonyMethod(typeof(AircraftMissionSync), nameof(FlightRamPrefix)));
            return true;
        }

        private static bool SortiePrefix(Pawn aircraft, IntVec3 start, IntVec3 end, object mode, ref string reason, ref bool __result)
            => SendGroundOrder(aircraft, start, end, Convert.ToInt32(mode), ref reason, ref __result);

        private static bool RamPrefix(Pawn aircraft, IntVec3 center, ref string reason, ref bool __result)
            => SendGroundOrder(aircraft, center, center, Ram, ref reason, ref __result);

        private static bool SendGroundOrder(Pawn aircraft, IntVec3 start, IntVec3 end, int mode, ref string reason, ref bool result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || aircraft?.Faction?.IsPlayer != true)
                return true;
            Multiplayer.RequestAction(groundActionId, 1, new object[] { aircraft, aircraft.Map, start, end, mode }, Completed);
            reason = null;
            result = true;
            return false;
        }

        private static void Completed(ActionStatus status, object result, string reason)
        {
            if (status != ActionStatus.Completed || result is not true)
                Messages.Message(string.IsNullOrEmpty(reason) ? "Aircraft mission no longer available." : reason,
                    MessageTypeDefOf.RejectInput, false);
        }

        private static bool GroundAttack(Pawn aircraft, Map map, IntVec3 start, IntVec3 end, int mode)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || aircraft == null || !aircraft.Spawned || aircraft.Map != map
                || aircraft.Faction?.IsPlayer != true || !Multiplayer.CanControl(player, aircraft)
                || !start.InBounds(map) || !end.InBounds(map))
                return false;

            using (Multiplayer.ColonyScope(aircraft.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                if (mode == Ram)
                    return (bool)startRam.Invoke(null, new object[] { aircraft, start, null });
                return Enum.IsDefined(modeType, mode) && (bool)startSortie.Invoke(null,
                    new object[] { aircraft, start, end, Enum.ToObject(modeType, mode), null });
            }
        }

        // Preserve the upstream cell and line targeting UI. Send only the completed selection.
        private static bool FlightSortiePrefix(TravellingTransporters flight, MapParent target, object sortie, object mode)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;
            Map map = target?.Map;
            if (map == null)
                return false;
            CameraJumper.TryJump(new GlobalTargetInfo(map.Center, map));
            Action<IntVec3, IntVec3> selected = (start, end) => SendFlightOrder(flight, map, start, end, Convert.ToInt32(mode));
            beginSortie.Invoke(null, new object[] { map, sortie, selected, mode, null });
            return false;
        }

        private static bool FlightRamPrefix(TravellingTransporters flight, MapParent target, Pawn aircraft)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;
            Map map = target?.Map;
            if (map == null || aircraft == null)
                return false;
            CameraJumper.TryJump(new GlobalTargetInfo(map.Center, map));
            Action<IntVec3> selected = center => SendFlightOrder(flight, map, center, center, Ram);
            beginRam.Invoke(null, new object[] { aircraft, map, aircraft.Rotation, selected, null });
            return false;
        }

        private static void SendFlightOrder(TravellingTransporters flight, Map map, IntVec3 start, IntVec3 end, int mode)
        {
            Multiplayer.RequestAction(flightActionId, 1, new object[] { flight, map, start, end, mode }, Completed);
        }

        private static bool ChangeFlight(TravellingTransporters flight, Map map, IntVec3 start, IntVec3 end, int mode)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || flight == null || flight.Destroyed || !flight.Spawned
                || !ReferenceEquals(flight.def, flightDef.GetValue(null)) || map == null || !Find.Maps.Contains(map)
                || !start.InBounds(map) || !end.InBounds(map))
                return false;
            MapParent target = Find.WorldObjects.MapParentAt(flight.destinationTile);
            if (target?.Map != map)
                return false;

            object[] args = { flight, false };
            var aircraft = (List<Pawn>)aircraftOf.Invoke(null, args);
            if (args[1] is not true || aircraft.Count == 0 || aircraft.Exists(p => !Multiplayer.CanControl(player, p)))
                return false;
            Pawn first = aircraft[0];
            if (first.Faction?.IsPlayer != true)
                return false;

            using (Multiplayer.ColonyScope(first.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                if (!flight.IsPlayerControlled)
                    return false;
                if (mode == Ram)
                {
                    if (aircraft.Count != 1 || ramOf.Invoke(null, new object[] { first }) == null
                        || ramBlock.Invoke(null, new object[] { first, aircraft.Count, true, target }) != null
                        || impactBlock.Invoke(null, new object[] { first, map, start, first.Rotation }) != null)
                        return false;
                    flight.arrivalAction = (TransportersArrivalAction)Activator.CreateInstance(ramArrival, target, start, first.Rotation);
                    return true;
                }

                if (!Enum.IsDefined(modeType, mode))
                    return false;
                object sortieMode = Enum.ToObject(modeType, mode);
                if (sortieBlock.Invoke(null, new object[] { aircraft, true, target, sortieMode }) != null)
                    return false;
                foreach (Pawn pawn in aircraft)
                {
                    if (inFlightBlock.Invoke(null, new object[] { pawn, map, sortieMode }) != null)
                        continue;
                    object profile = sortieOf.Invoke(null, new object[] { pawn });
                    if (profile == null || lineBlock.Invoke(null, new object[] { map, start, end, profile }) != null)
                        continue;

                    flight.arrivalAction = (TransportersArrivalAction)Activator.CreateInstance(sortieArrival, target, start, end, sortieMode);
                    return true;
                }
                return false;
            }
        }
    }
}
