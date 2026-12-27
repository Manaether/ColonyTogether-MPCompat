using System;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WH40k
{
    internal static class VehicleCrewSync
    {
        private static string clearGunnerTargetActionId;
        private static Type occupantsType;
        private static PropertyInfo gunneryProp;
        private static MethodInfo clearForcedTargetMethod;

        [ThreadStatic]
        private static bool runningHostClear;

        public static string Install(Harmony harmony)
        {
            int synced = 0;

            Type crewCmdType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleCrewCommands");
            Type boardingType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleBoardingUtility");
            occupantsType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.CompVehicleOccupants");
            Type gunnerCtrlType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleGunnerController");
            Type seatRoleType = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleSeatRole");

            if (crewCmdType != null && occupantsType != null)
            {
                synced += TrySync(AccessTools.Method(crewCmdType, "Unboard", new[] { occupantsType, typeof(Pawn) }));
                synced += TrySync(AccessTools.Method(crewCmdType, "ChangeSeat", new[] { occupantsType, typeof(Pawn), typeof(string) }));
            }

            if (boardingType != null && seatRoleType != null)
            {
                synced += TrySync(AccessTools.Method(boardingType, "TryOrderBoard", new[] { typeof(Pawn), typeof(Pawn), seatRoleType }));
            }

            bool gunnerOk = InstallClearGunnerRelay(harmony, gunnerCtrlType);
            return $"crewSynced={synced}, gunnerClear={gunnerOk}";
        }

        private static int TrySync(MethodInfo method)
        {
            if (method == null)
                return 0;

            string result = Multiplayer.RegisterSyncMethod(method, ActionPolicy.None);
            return Startup.IsRefused(result) ? 0 : 1;
        }

        private static bool InstallClearGunnerRelay(Harmony harmony, Type gunnerCtrlType)
        {
            if (gunnerCtrlType == null || occupantsType == null)
                return false;

            gunneryProp = AccessTools.Property(occupantsType, "Gunnery");
            clearForcedTargetMethod = AccessTools.Method(gunnerCtrlType, "ClearForcedTarget", new[] { typeof(string) });
            if (gunneryProp == null || clearForcedTargetMethod == null)
                return false;

            clearGunnerTargetActionId = Multiplayer.RegisterAction(
                typeof(VehicleCrewSync),
                nameof(Wh40kClearGunnerTargetAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(clearGunnerTargetActionId))
                return false;

            harmony.Patch(clearForcedTargetMethod,
                prefix: new HarmonyMethod(typeof(VehicleCrewSync), nameof(ClearForcedTarget_Prefix)));
            return true;
        }

        private static bool ClearForcedTarget_Prefix(object __instance, string portId)
        {
            if (runningHostClear || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null || string.IsNullOrEmpty(portId))
                return true;

            ThingComp owner = FindOwnerComp(__instance);
            if (owner == null)
                return true;

            Multiplayer.RequestAction(
                clearGunnerTargetActionId,
                1,
                new object[] { owner, portId },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_WH40k] Clear gunner target rejected: " + reason);
                });
            return false;
        }

        private static ThingComp FindOwnerComp(object gunnerController)
        {
            var selected = Find.Selector?.SingleSelectedThing as ThingWithComps;
            if (selected != null)
            {
                ThingComp comp = GetMatchingComp(selected, gunnerController);
                if (comp != null)
                    return comp;
            }

            Map map = Find.CurrentMap;
            if (map?.mapPawns?.AllPawnsSpawned != null)
            {
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                {
                    ThingComp comp = GetMatchingComp(pawn, gunnerController);
                    if (comp != null)
                        return comp;
                }
            }

            return null;
        }

        private static ThingComp GetMatchingComp(ThingWithComps thing, object gunnerController)
        {
            if (thing?.AllComps == null)
                return null;

            for (int i = 0; i < thing.AllComps.Count; i++)
            {
                ThingComp comp = thing.AllComps[i];
                if (comp != null && occupantsType.IsInstanceOfType(comp) && ReferenceEquals(gunneryProp.GetValue(comp), gunnerController))
                    return comp;
            }

            return null;
        }

        private static bool Wh40kClearGunnerTargetAction(ThingComp occupantsComp, string portId)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || occupantsComp?.parent == null || string.IsNullOrEmpty(portId))
                return false;

            if (Multiplayer.ControlRefusal(player, occupantsComp.parent).Length > 0)
                return false;

            object gunnery = gunneryProp.GetValue(occupantsComp);
            if (gunnery == null)
                return false;

            using (Multiplayer.ColonyScope(occupantsComp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostClear = true;
                try
                {
                    clearForcedTargetMethod.Invoke(gunnery, new object[] { portId });
                }
                finally
                {
                    runningHostClear = false;
                }
            }

            return true;
        }
    }
}
