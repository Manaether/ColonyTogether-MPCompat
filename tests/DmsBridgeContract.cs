using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

internal static partial class Behavior
{
    private static void DmsBridgeContract(params Assembly[] assemblies)
    {
        // Keep the reviewed methods individually identifiable across upstream rebuilds.
        // A new bridgeable action can be discovered without updating a version allowlist.
        const string requiredBridgeMethods = """
            Exosuit.Building_FieldDock Void SetLocked(Boolean)
            Exosuit.Building_MaintenanceBay Void <GetGizmos>g__SyncAutoRepair()
            Exosuit.Building_MaintenanceBay Void <GetGizmos>g__SyncPreferMelee()
            Exosuit.Building_MaintenanceBay Void <GetGizmos>g__SyncPreferModule()
            Exosuit.Building_MaintenanceBay Void CancelForcedSeparation()
            Exosuit.Building_MaintenanceBay Void OrderAssistNow(Verse.Pawn)
            Exosuit.Building_MaintenanceBay Void OrderDeploy()
            Exosuit.Building_MaintenanceBay Void RequestForcedSeparation()
            Exosuit.Building_MaintenanceBay Void SetAlertDeploy(Boolean)
            Exosuit.Building_MaintenanceBay Void SetAutoAssist(Boolean, Verse.Pawn)
            Exosuit.Building_MaintenanceBay Void SetAutoRedeploy(Boolean)
            Exosuit.Building_MaintenanceBay Void SyncAbandon()
            Exosuit.Building_MaintenanceBay Void SyncDismantleAll()
            Exosuit.Building_MaintenanceBay Void ToggleAutoRepair()
            Exosuit.Building_MaintenanceBay Void Undock()
            Exosuit.CompExosuitDrone Void Escort(Verse.Pawn)
            Exosuit.CompExosuitDrone Void ForgetHome()
            Exosuit.CompExosuitDrone Void GuardHere()
            Exosuit.CompExosuitDrone Void GuardHome()
            Exosuit.CompExosuitDrone Void OrderSetHome(Exosuit.Building_MaintenanceBay)
            Exosuit.CompExosuitDrone Void Recall()
            Exosuit.CompExosuitDrone Void Standby()
            Exosuit.CompWeaponRack Void DrawByPlayer()
            Exosuit.CompWeaponRack Void StowByPlayer()
            Exosuit.CompWeaponRack Void UnloadByPlayer()
            Exosuit.DroneUtility Void OrderBoard(Verse.Pawn, Verse.Pawn)
            Exosuit.DroneUtility Void OrderHandOver(Verse.Pawn)
            Exosuit.FieldDockUtility Void OrderDismount(Verse.Pawn)
            Exosuit.ITab_Exosuit Void <GizmoFloatMenu>g__SyncCancelInstall(Exosuit.Building_MaintenanceBay, Verse.Thing)
            Exosuit.ITab_Exosuit Void <GizmoFloatMenu>g__SyncRequestInstall(Exosuit.Building_MaintenanceBay, Verse.Thing)
            Exosuit.ITab_Exosuit Void <GizmoFloatMenu>g__SyncRequestReplace(Exosuit.Building_MaintenanceBay, Verse.Thing)
            Exosuit.ITab_Exosuit Void <GizmoFloatMenu>g__SyncRequestReplaceCoreKeepModules(Exosuit.Building_MaintenanceBay, Verse.Thing)
            Exosuit.ITab_Exosuit Void <GizmoFloatMenu>g__SyncRequestReplaceCoreRemoveAll(Exosuit.Building_MaintenanceBay, Verse.Thing)
            Fortified.Building_TurretCapacity Void <GetGizmos>g__SyncBunkerExit()
            Fortified.Building_WorkTableAutonomous Void <GetGizmos>g__SyncCancelBill()
            Fortified.Building_WorkTableAutonomous Void <GetGizmos>g__SyncTestDone()
            Fortified.CompAirSupportSummoner Void DoEffect(Verse.LocalTargetInfo)
            Fortified.CompAmmoSwitch Void SyncedQueueSwitchJob(Verse.Thing, Verse.Pawn, Int32)
            Fortified.CompAmmoSwitch Void SyncedSwitchInstantly(Verse.Thing, Int32)
            Fortified.CompBuildingMover Void SyncedDoorToggle(Fortified.CompBuildingMover)
            Fortified.CompBuildingMover Void SyncedMove(Fortified.CompBuildingMover, Verse.IntVec3)
            Fortified.CompBuildingMover Void SyncedRotate(Fortified.CompBuildingMover)
            Fortified.CompBuildingMover Void SyncedSignalAction(Fortified.CompBuildingMover, Int32)
            Fortified.CompBuildingMover Void SyncedToggle(Fortified.CompBuildingMover)
            Fortified.CompDeadManSwitch Void <CompGetGizmosExtra>g__SyncOutgoing()
            Fortified.CompDeadManSwitch Void <CompGetGizmosExtra>g__SyncWake()
            Fortified.CompDeployableGun Void SyncedSetUp(Verse.ThingWithComps, Verse.IntVec3, Verse.Pawn)
            Fortified.CompDrone Void ReturnToPlatform(Boolean)
            Fortified.CompExplosiveWithComposite Void <CompGetGizmosExtra>g__SyncTriggerCountdown()
            Fortified.CompIncidentMaker Void <CompGetGizmosExtra>g__SyncStartWarmup()
            Fortified.CompIncidentMaker Void <CompGetGizmosExtra>g__SyncStopWarmup()
            Fortified.CompIncidentMaker Void <CompGetGizmosExtra>g__SyncTriggerIncident()
            Fortified.CompMechPlatform Void <AreaOptions>g__SyncSelectedArea(Verse.Area, Fortified.CompMechPlatform)
            Fortified.CompMechPlatform Void <AreaOptions>g__SyncUnrestricted(Fortified.CompMechPlatform)
            Fortified.CompMechPlatform Void <CompGetGizmosExtra>g__SyncDevEmpty()
            Fortified.CompMechPlatform Void <CompGetGizmosExtra>g__SyncFill()
            Fortified.CompMechPlatform Void <CompGetGizmosExtra>g__SyncRetract()
            Fortified.CompMechPlatform Void <CompGetGizmosExtra>g__SyncToggle()
            Fortified.CompMechPlatform Void <CompGetGizmosExtra>g__SyncedTrySpawnPawns()
            Fortified.CompMechPlatform Void <SpawnKindOptions>g__SyncSelectedKind(Verse.PawnKindDef, Fortified.CompMechPlatform)
            Fortified.CompPaintable Void CancelPaintRequest()
            Fortified.CompRecycleable Void SetDesignated(Verse.Thing, Boolean)
            Fortified.CompSignalRemote Void SyncedSend(Fortified.CompSignalRemote, System.String)
            Fortified.MechModificationOrders Void OrderInstall(Verse.Pawn, Verse.ThingDef, Verse.Thing, Int32, Boolean, Boolean)
            Fortified.MechModificationOrders Void OrderUninstall(Verse.Pawn, Verse.HediffDef, Int32, Boolean)
            Fortified.MinifiedThingDeployable Void SyncedDeploy(Fortified.MinifiedThingDeployable, Verse.IntVec3, Verse.Pawn)
            Fortified.SubturretGizmo Void <GetTurretOptions>g__SyncCurrentTurret(Fortified.CompMultipleTurretGun, System.String)
            """;
        const string excludedBridgeMethods = """
            Exosuit.CompExosuitDrone Void ApplyConfig(System.Nullable`1[System.Single], System.Nullable`1[System.Single], System.Nullable`1[System.Boolean], System.Nullable`1[System.Single])
            Exosuit.Building_MaintenanceBay+<>c__DisplayClass Void <GetGizmos>g__SyncGetIn()
            Exosuit.Building_MaintenanceBay+<>c__DisplayClass Void <GetGizmos>g__SyncGetInManyPawns()
            Exosuit.Building_MaintenanceBay+<>c__DisplayClass Void <GetGizmos>g__SyncGetInOnePawn()
            Fortified.CompPaintable Void RequestPaint(UnityEngine.Color, UnityEngine.Color, UnityEngine.Color, Fortified.FFF_CamoDef, Single, Fortified.FFF_OverlayDef)
            Fortified.FloatMenuOptionProvider_RepairSelf+<>c__DisplayClass Void <GetSingleOptionFor>g__SyncRepairMech()
            Fortified.RoyalTitlePermitWorker_CallAirSupport Void OrderForceTarget(Verse.LocalTargetInfo)
            Fortified.RoyalTitlePermitWorker_MechJoin+<>c__DisplayClass Void <GetCaravanGizmos>g__SyncPawnToCaravan()
            Fortified.RoyalTitlePermitWorker_MechJoin+<>c__DisplayClass Void <GetRoyalAidOptions>g__SyncCallFaction()
            Fortified.SubTurret Void <ClearTarget>g__SyncClearTarget(Fortified.SubTurret)
            Fortified.SubTurret Void <Targetting>g__SyncTarget(Verse.LocalTargetInfo, Fortified.SubTurret)
            Fortified.SubturretGizmo Void <GizmoOnGUI>g__SyncAutoFire(Fortified.SubTurret, <>c__DisplayClass ByRef)
            """;

        var bridge = Mod("DeadManSwitch", "SyncMethodBridge");
        var getTypes = AccessTools.Method(bridge, "GetLoadableTypes");
        var hasAttribute = AccessTools.Method(bridge, "HasRwmtSyncAttribute");
        var canBridge = AccessTools.Method(bridge, "CanBridgeMethod");
        const BindingFlags declaredMethods = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var supported = new HashSet<string>(StringComparer.Ordinal);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asm in assemblies)
        {
            var types = (Type[])getTypes.Invoke(null, [asm]);
            foreach (var type in types.Where(t => t != null && !t.ContainsGenericParameters))
            {
                foreach (var method in type.GetMethods(declaredMethods))
                {
                    bool annotated = method.CustomAttributes.Any(attr =>
                        attr.AttributeType.FullName == "Multiplayer.API.SyncMethodAttribute");
                    bool detected = (bool)hasAttribute.Invoke(null, [method]);
                    if (annotated != detected)
                        throw new InvalidOperationException("RWMT attribute detection changed for " + BridgeMethodSignature(method));
                    if (!annotated)
                        continue;

                    var destination = (bool)canBridge.Invoke(null, [method]) ? supported : excluded;
                    destination.Add(BridgeMethodSignature(method));
                }
            }
        }

        string[] required = requiredBridgeMethods.Split('\n', StringSplitOptions.TrimEntries);
        string[] expectedExclusions = excludedBridgeMethods.Split('\n', StringSplitOptions.TrimEntries);
        var differences = required.Except(supported).Select(m => "Missing bridge method: " + m)
            .Concat(excluded.Except(expectedExclusions).Select(m => "Unreviewed bridge exclusion: " + m))
            .Concat(expectedExclusions.Except(excluded).Select(m => "Changed known bridge exclusion: " + m))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Check(differences.Length == 0,
            differences.Length == 0 ? "RWMT Exosuit and Fortified bridge method contracts" :
                "RWMT bridge method contracts changed:\n" + string.Join("\n", differences));
    }

    private static string BridgeMethodSignature(MethodInfo method)
    {
        // Roslyn renumbers generated local-function and closure names after unrelated edits.
        string signature = method.DeclaringType.FullName + " " + method;
        signature = Regex.Replace(signature, @"(<>c__DisplayClass)\d+_\d+", "$1");
        return Regex.Replace(signature, @"\|\d+(?:_\d+)?\(", "(");
    }
}
