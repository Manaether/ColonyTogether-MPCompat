using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

namespace MPCompat_DeadManSwitch
{
    internal static class FortifiedAndExosuitSync
    {
        private static string boardBayActionId;
        private static MethodInfo bayCanAcceptPawnMethod;
        private static JobDef wgGetInWalkerCoreDef;

        private static string subTurretSetTargetActionId;
        private static string subTurretClearTargetActionId;
        private static string subTurretAutoFireActionId;
        private static string subTurretRemoveWeaponActionId;

        private static Type multiTurretCompType;
        private static FieldInfo multiTurretListField;
        private static FieldInfo subTurretParentField;
        private static FieldInfo subTurretIdField;
        private static FieldInfo subTurretTargetForcedField;
        private static FieldInfo subTurretCurrentTargetField;
        private static MethodInfo subTurretClearTargetMethod;
        private static MethodInfo subTurretSwitchAutoFireMethod;
        private static MethodInfo subTurretRemoveWeaponMethod;

        private static string repairSelfActionId;
        private static JobDef fffRepairSelfDef;

        private static FieldInfo permitCallerField;
        private static FieldInfo permitMapField;
        private static FieldInfo permitDefField;
        private static FieldInfo permitFreeField;

        private static Type airSupportType;
        private static MethodInfo airSupportOrderForceTargetMethod;
        private static MethodInfo airSupportAfterCallMethod;
        private static string airSupportActionId;
        private static readonly ConditionalWeakTable<object, Faction> airSupportFactions = new ConditionalWeakTable<object, Faction>();

        private static Type customShuttleType;
        private static FieldInfo customShuttleFactionField;
        private static MethodInfo customShuttleCallMethod;
        private static string customShuttleActionId;

        private static Type mechJoinType;
        private static FieldInfo mechJoinFactionField;
        private static FieldInfo mechJoinMechanitorField;
        private static MethodInfo mechJoinCallPawnMethod;
        private static MethodInfo mechJoinCaravanMethod;
        private static string mechJoinActionId;
        private static string mechJoinCaravanActionId;

        private static Type pawnJoinType;
        private static FieldInfo pawnJoinFactionField;
        private static MethodInfo pawnJoinCallPawnMethod;
        private static MethodInfo pawnJoinCaravanMethod;
        private static string pawnJoinActionId;
        private static string pawnJoinCaravanActionId;

        private static Type traderPermitType;
        private static MethodInfo traderDoEffectMethod;
        private static string traderPermitActionId;

        [ThreadStatic]
        private static bool runningHostSubTurret;

        [ThreadStatic]
        private static bool runningHostPermit;

        public static string Install(Harmony harmony, bool hasExosuit, bool hasFortified)
        {
            bool boardOk = hasExosuit && InstallExosuitBayBoarding(harmony);
            bool subTurretOk = hasFortified && InstallSubTurretSync(harmony);
            bool repairOk = hasFortified && InstallRepairSelfSync(harmony);
            bool paintMech = hasFortified && InstallPaintFilter(harmony, "Mech");
            bool paintBuilding = hasFortified && InstallPaintFilter(harmony, "Building");
            string permits = hasFortified ? InstallFortifiedPermits(harmony) : "skipped";

            return $"bayBoard={boardOk}, subTurret={subTurretOk}, repairSelf={repairOk}, fffPermits={permits}, paintMech={paintMech}, paintBuilding={paintBuilding}";
        }

        // Fortified evaluates the filter lazily, including during right-click Contains().
        // Guard just that predicate so a factionless candidate cannot hide later jobs.
        private static bool InstallPaintFilter(Harmony harmony, string scannerName)
        {
            Type scanner = AccessTools.TypeByName("Fortified.WorkGiver_Paint" + scannerName);
            Type closure = scanner?.GetNestedType("<>c", BindingFlags.NonPublic);
            if (closure == null)
                return false;

            MethodInfo target = null;
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(closure))
            {
                if (!method.Name.StartsWith("<PotentialWorkThingsGlobal>b__", StringComparison.Ordinal)
                    || method.ReturnType != typeof(bool))
                    continue;

                ParameterInfo[] args = method.GetParameters();
                if (args.Length != 1 || args[0].ParameterType != typeof(Thing))
                    continue;
                if (target != null)
                    return false;
                target = method;
            }

            if (target == null)
                return false;

            harmony.Patch(target, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(PaintFilterPrefix)));
            return true;
        }

        private static bool PaintFilterPrefix(Thing __0, ref bool __result)
        {
            if (__0?.Faction?.def != null)
                return true;

            __result = false;
            return false;
        }

        private static bool InstallExosuitBayBoarding(Harmony harmony)
        {
            Type mechUtilType = AccessTools.TypeByName("Exosuit.MechUtility");
            Type bayType = AccessTools.TypeByName("Exosuit.Building_MaintenanceBay");
            Type jobDefOfType = AccessTools.TypeByName("Exosuit.JobDefOf");
            if (mechUtilType == null || bayType == null || jobDefOfType == null)
                return false;

            MethodInfo confirmMethod = AccessTools.Method(
                mechUtilType,
                "ConfirmBoardingThen",
                new[] { typeof(Pawn), bayType, typeof(Action) });
            bayCanAcceptPawnMethod = AccessTools.Method(bayType, "CanAcceptPawn", new[] { typeof(Pawn) });
            wgGetInWalkerCoreDef = AccessTools.Field(jobDefOfType, "WG_GetInWalkerCore")?.GetValue(null) as JobDef;

            if (confirmMethod == null || bayCanAcceptPawnMethod == null || wgGetInWalkerCoreDef == null)
                return false;

            boardBayActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync),
                nameof(ExosuitBoardBayAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(boardBayActionId))
                return false;

            harmony.Patch(confirmMethod,
                prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(ConfirmBoardingThen_Prefix)));
            return true;
        }

        private static void ConfirmBoardingThen_Prefix(Pawn __0, Building __1, ref Action __2)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __0 == null || __1 == null || __2 == null)
                return;

            string methodName = __2.Method?.Name;
            if (methodName == null || !methodName.Contains("SyncGetIn", StringComparison.Ordinal))
                return;

            Pawn pilot = __0;
            Building bay = __1;
            __2 = () =>
            {
                Multiplayer.RequestAction(
                    boardBayActionId,
                    1,
                    new object[] { pilot, bay },
                    (status, _, reason) =>
                    {
                        if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                            Log.Warning("[MPCompat_DeadManSwitch] Exosuit bay boarding rejected: " + reason);
                    });
            };
        }

        private static bool ExosuitBoardBayAction(Pawn pilot, Building bay)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || pilot == null || bay == null)
                return false;

            if (!pilot.Spawned || !bay.Spawned || pilot.DeadOrDowned)
                return false;

            if (Multiplayer.ControlRefusal(player, pilot).Length > 0
                || Multiplayer.ControlRefusal(player, bay).Length > 0)
            {
                return false;
            }

            using (Multiplayer.ColonyScope(pilot.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                var report = (AcceptanceReport)bayCanAcceptPawnMethod.Invoke(bay, new object[] { pilot });
                if (!report.Accepted)
                    return false;

                Job job = JobMaker.MakeJob(wgGetInWalkerCoreDef, bay);
                pilot.jobs.StartJob(job, JobCondition.InterruptForced, null, false, true, null, null, false, false, null, false, true, false);
            }

            return true;
        }

        private static bool InstallSubTurretSync(Harmony harmony)
        {
            Type subTurretType = AccessTools.TypeByName("Fortified.SubTurret");
            multiTurretCompType = AccessTools.TypeByName("Fortified.CompMultipleTurretGun");
            if (subTurretType == null || multiTurretCompType == null)
                return false;

            multiTurretListField = AccessTools.Field(multiTurretCompType, "turrets");
            subTurretParentField = AccessTools.Field(subTurretType, "parent");
            subTurretIdField = AccessTools.Field(subTurretType, "ID");
            subTurretTargetForcedField = AccessTools.Field(subTurretType, "targetForced");
            subTurretCurrentTargetField = AccessTools.Field(subTurretType, "currentTarget");
            subTurretClearTargetMethod = AccessTools.Method(subTurretType, "ClearTarget", Type.EmptyTypes);
            subTurretSwitchAutoFireMethod = AccessTools.Method(subTurretType, "SwitchAutoFire", new[] { typeof(bool) });
            subTurretRemoveWeaponMethod = AccessTools.Method(subTurretType, "RemoveWeapon", new[] { typeof(bool) });

            MethodInfo syncTargetMethod = FindSubTurretSyncTarget(subTurretType);

            if (multiTurretListField == null
                || subTurretParentField == null
                || subTurretIdField == null
                || subTurretTargetForcedField == null
                || subTurretCurrentTargetField == null
                || subTurretClearTargetMethod == null
                || subTurretSwitchAutoFireMethod == null
                || subTurretRemoveWeaponMethod == null)
            {
                return false;
            }

            subTurretSetTargetActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedSubTurretSetTargetAction), 1, ActionPolicy.CancelNullArguments);
            subTurretClearTargetActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedSubTurretClearTargetAction), 1, ActionPolicy.CancelNullArguments);
            subTurretAutoFireActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedSubTurretAutoFireAction), 1, ActionPolicy.CancelNullArguments);
            subTurretRemoveWeaponActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedSubTurretRemoveWeaponAction), 1, ActionPolicy.CancelNullArguments);

            if (syncTargetMethod != null && !string.IsNullOrEmpty(subTurretSetTargetActionId))
            {
                harmony.Patch(syncTargetMethod,
                    prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(SubTurretSyncTarget_Prefix)));
            }

            if (!string.IsNullOrEmpty(subTurretClearTargetActionId))
            {
                harmony.Patch(subTurretClearTargetMethod,
                    prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(SubTurretClearTarget_Prefix)));
            }

            if (!string.IsNullOrEmpty(subTurretAutoFireActionId))
            {
                harmony.Patch(subTurretSwitchAutoFireMethod,
                    prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(SubTurretAutoFire_Prefix)));
            }

            if (!string.IsNullOrEmpty(subTurretRemoveWeaponActionId))
            {
                harmony.Patch(subTurretRemoveWeaponMethod,
                    prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(SubTurretRemoveWeapon_Prefix)));
            }

            return true;
        }

        private static MethodInfo FindSubTurretSyncTarget(Type subTurretType)
        {
            const BindingFlags Flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo match = ScanForSyncTarget(subTurretType, subTurretType, Flags);
            if (match != null)
                return match;

            foreach (Type nested in subTurretType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                match = ScanForSyncTarget(nested, subTurretType, Flags);
                if (match != null)
                    return match;
            }

            return null;
        }

        private static MethodInfo ScanForSyncTarget(Type owner, Type subTurretType, BindingFlags flags)
        {
            foreach (MethodInfo method in owner.GetMethods(flags))
            {
                if (!method.Name.Contains("SyncTarget", StringComparison.Ordinal))
                    continue;

                ParameterInfo[] p = method.GetParameters();
                if (p.Length == 2 && p[0].ParameterType == typeof(LocalTargetInfo) && p[1].ParameterType == subTurretType)
                    return method;
            }

            return null;
        }

        private static bool SubTurretSyncTarget_Prefix(LocalTargetInfo __0, object __1)
        {
            if (runningHostSubTurret || !Multiplayer.InSession || Multiplayer.IsHost || __1 == null)
                return true;

            if (!TryGetSubTurretKey(__1, out Thing parent, out string turretId))
                return true;

            Multiplayer.RequestAction(subTurretSetTargetActionId, 1, new object[] { parent, turretId, __0 },
                (status, _, reason) => LogReject("SubTurret set target", status, reason));
            return false;
        }

        private static bool SubTurretClearTarget_Prefix(object __instance)
        {
            if (runningHostSubTurret || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            if (!TryGetSubTurretKey(__instance, out Thing parent, out string turretId))
                return true;

            Multiplayer.RequestAction(subTurretClearTargetActionId, 1, new object[] { parent, turretId },
                (status, _, reason) => LogReject("SubTurret clear target", status, reason));
            return false;
        }

        private static bool SubTurretAutoFire_Prefix(object __instance, bool value)
        {
            if (runningHostSubTurret || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            if (!TryGetSubTurretKey(__instance, out Thing parent, out string turretId))
                return true;

            Multiplayer.RequestAction(subTurretAutoFireActionId, 1, new object[] { parent, turretId, value },
                (status, _, reason) => LogReject("SubTurret autofire", status, reason));
            return false;
        }

        private static bool SubTurretRemoveWeapon_Prefix(object __instance, bool drop)
        {
            if (runningHostSubTurret || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            if (!TryGetSubTurretKey(__instance, out Thing parent, out string turretId))
                return true;

            Multiplayer.RequestAction(subTurretRemoveWeaponActionId, 1, new object[] { parent, turretId, drop },
                (status, _, reason) => LogReject("SubTurret remove weapon", status, reason));
            return false;
        }

        private static bool TryGetSubTurretKey(object subTurret, out Thing parent, out string turretId)
        {
            parent = subTurretParentField.GetValue(subTurret) as Thing;
            turretId = subTurretIdField.GetValue(subTurret) as string;
            return parent != null && !string.IsNullOrEmpty(turretId);
        }

        private static object FindSubTurret(Thing parent, string turretId)
        {
            if (parent is not ThingWithComps twc || string.IsNullOrEmpty(turretId))
                return null;

            ThingComp comp = null;
            var comps = twc.AllComps;
            for (int i = 0; i < comps.Count; i++)
            {
                if (multiTurretCompType.IsInstanceOfType(comps[i]))
                {
                    comp = comps[i];
                    break;
                }
            }

            if (comp == null)
                return null;

            var list = multiTurretListField.GetValue(comp) as IList;
            if (list == null)
                return null;

            for (int i = 0; i < list.Count; i++)
            {
                object item = list[i];
                if (item != null && string.Equals(subTurretIdField.GetValue(item) as string, turretId, StringComparison.Ordinal))
                    return item;
            }

            return null;
        }

        private static bool FortifiedSubTurretSetTargetAction(Thing parent, string turretId, LocalTargetInfo target)
        {
            return ExecuteSubTurretAction(parent, turretId, sub =>
            {
                subTurretTargetForcedField.SetValue(sub, true);
                subTurretCurrentTargetField.SetValue(sub, target);
            });
        }

        private static bool FortifiedSubTurretClearTargetAction(Thing parent, string turretId)
        {
            return ExecuteSubTurretAction(parent, turretId, sub =>
                subTurretClearTargetMethod.Invoke(sub, Array.Empty<object>()));
        }

        private static bool FortifiedSubTurretAutoFireAction(Thing parent, string turretId, bool value)
        {
            return ExecuteSubTurretAction(parent, turretId, sub =>
                subTurretSwitchAutoFireMethod.Invoke(sub, new object[] { value }));
        }

        private static bool FortifiedSubTurretRemoveWeaponAction(Thing parent, string turretId, bool drop)
        {
            return ExecuteSubTurretAction(parent, turretId, sub =>
                subTurretRemoveWeaponMethod.Invoke(sub, new object[] { drop }));
        }

        private static bool ExecuteSubTurretAction(Thing parent, string turretId, Action<object> apply)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || parent == null)
                return false;

            if (Multiplayer.ControlRefusal(player, parent).Length > 0)
                return false;

            object sub = FindSubTurret(parent, turretId);
            if (sub == null)
                return false;

            using (Multiplayer.ColonyScope(parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostSubTurret = true;
                try
                {
                    apply(sub);
                }
                finally
                {
                    runningHostSubTurret = false;
                }
            }

            return true;
        }

        private static bool InstallRepairSelfSync(Harmony harmony)
        {
            Type providerType = AccessTools.TypeByName("Fortified.FloatMenuOptionProvider_RepairSelf");
            Type defOfType = AccessTools.TypeByName("Fortified.FFF_DefOf");
            if (providerType == null || defOfType == null)
                return false;

            MethodInfo getOption = AccessTools.Method(providerType, "GetSingleOptionFor", new[] { typeof(Pawn), typeof(FloatMenuContext) });
            fffRepairSelfDef = AccessTools.Field(defOfType, "FFF_RepairSelf")?.GetValue(null) as JobDef;
            if (getOption == null || fffRepairSelfDef == null)
                return false;

            repairSelfActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedRepairSelfAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(repairSelfActionId))
                return false;

            harmony.Patch(getOption,
                postfix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(RepairSelf_GetOption_Postfix)));
            return true;
        }

        private static void RepairSelf_GetOption_Postfix(Pawn clickedPawn, ref FloatMenuOption __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || clickedPawn == null || __result?.action == null)
                return;

            Pawn target = clickedPawn;
            __result.action = () =>
            {
                Multiplayer.RequestAction(repairSelfActionId, 1, new object[] { target },
                    (status, _, reason) => LogReject("RepairSelf", status, reason));
            };
        }

        private static bool FortifiedRepairSelfAction(Pawn pawn)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || pawn == null || !pawn.Spawned || pawn.DeadOrDowned)
                return false;

            if (Multiplayer.ControlRefusal(player, pawn).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(pawn.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                Job job = JobMaker.MakeJob(fffRepairSelfDef, pawn);
                pawn.jobs.StartJob(job, JobCondition.None, null, false, true, null, null, false, false, null, false, true, false);
            }

            return true;
        }

        private static string InstallFortifiedPermits(Harmony harmony)
        {
            permitCallerField = AccessTools.Field(typeof(RoyalTitlePermitWorker_Targeted), "caller");
            permitMapField = AccessTools.Field(typeof(RoyalTitlePermitWorker_Targeted), "map");
            permitDefField = AccessTools.Field(typeof(RoyalTitlePermitWorker), "def");
            permitFreeField = AccessTools.Field(typeof(RoyalTitlePermitWorker_Targeted), "free");

            int ok = 0;
            if (InstallAirSupportPermit(harmony)) ok++;
            if (InstallCustomShuttlePermit(harmony)) ok++;
            if (InstallMechJoinPermit(harmony)) ok++;
            if (InstallPawnJoinPermit(harmony)) ok++;
            if (InstallTraderPermit(harmony)) ok++;
            return $"{ok}/5";
        }

        private static bool InstallAirSupportPermit(Harmony harmony)
        {
            airSupportType = AccessTools.TypeByName("Fortified.RoyalTitlePermitWorker_CallAirSupport");
            if (airSupportType == null)
                return false;

            MethodInfo beginMethod = AccessTools.Method(airSupportType, "BeginCallSupport", new[] { typeof(Pawn), typeof(Map), typeof(Faction), typeof(bool) });
            airSupportAfterCallMethod = AccessTools.Method(airSupportType, "AfterCallActions", new[] { typeof(Pawn), typeof(Map), typeof(Faction), typeof(bool) });
            airSupportOrderForceTargetMethod = AccessTools.Method(airSupportType, "OrderForceTarget", new[] { typeof(LocalTargetInfo) });
            if (beginMethod == null || airSupportAfterCallMethod == null || airSupportOrderForceTargetMethod == null)
                return false;

            airSupportActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitAirSupportAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(airSupportActionId))
                return false;

            harmony.Patch(beginMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(AirSupport_Begin_Prefix)));
            harmony.Patch(airSupportAfterCallMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(AirSupport_AfterCall_Prefix)));
            harmony.Patch(airSupportOrderForceTargetMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(AirSupport_OrderForceTarget_Prefix)));
            return true;
        }

        private static void AirSupport_Begin_Prefix(object __instance, Faction faction)
        {
            if (__instance == null || faction == null)
                return;

            airSupportFactions.Remove(__instance);
            airSupportFactions.Add(__instance, faction);
        }

        private static bool AirSupport_AfterCall_Prefix()
        {
            return runningHostPermit || !Multiplayer.InSession || Multiplayer.IsHost;
        }

        private static bool AirSupport_OrderForceTarget_Prefix(object __instance, LocalTargetInfo target)
        {
            if (runningHostPermit || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            var caller = permitCallerField?.GetValue(__instance) as Pawn;
            var map = permitMapField?.GetValue(__instance) as Map;
            var permitDef = permitDefField?.GetValue(__instance) as RoyalTitlePermitDef;
            bool free = permitFreeField != null && (bool)permitFreeField.GetValue(__instance);
            airSupportFactions.TryGetValue(__instance, out Faction faction);

            if (caller == null || map == null || faction == null || permitDef == null)
                return true;

            Multiplayer.RequestAction(airSupportActionId, 1, new object[] { caller, map, faction, permitDef, free, target },
                (status, _, reason) => LogReject("AirSupport permit", status, reason));
            return false;
        }

        private static bool FortifiedPermitAirSupportAction(Pawn caller, Map map, Faction faction, RoyalTitlePermitDef permitDef, bool free, LocalTargetInfo target)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || caller == null || map == null || faction == null || permitDef == null)
                return false;

            if (!caller.Spawned || caller.Map != map || Multiplayer.ControlRefusal(player, caller).Length > 0)
                return false;

            object worker = Activator.CreateInstance(airSupportType);
            permitCallerField.SetValue(worker, caller);
            permitMapField.SetValue(worker, map);
            permitDefField.SetValue(worker, permitDef);
            permitFreeField.SetValue(worker, free);

            using (Multiplayer.ColonyScope(caller.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                LifterAndPermitSync.ValidatePermit(airSupportType, caller, faction, permitDef, free);
                // OrderForceTarget bypasses the validator installed by BeginCallSupport.
                float range = permitDef.royalAid.targetingRange;
                if (!target.IsValid || (target.HasThing && target.Thing.Map != map)
                    || !target.Cell.InBounds(map) || map.generatorDef?.isUnderground == true
                    || faction.HostileTo(Faction.OfPlayer) || target.Cell.Fogged(map)
                    || target.Cell.GetRoof(map)?.isThickRoof == true
                    || (range > 0f && target.Cell.DistanceTo(caller.Position) > range))
                    throw new InvalidOperationException("The air support target is no longer available.");
                runningHostPermit = true;
                try
                {
                    airSupportOrderForceTargetMethod.Invoke(worker, new object[] { target });
                    airSupportAfterCallMethod.Invoke(worker, new object[] { caller, map, faction, free });
                }
                finally
                {
                    runningHostPermit = false;
                }
            }

            return true;
        }

        private static bool InstallCustomShuttlePermit(Harmony harmony)
        {
            customShuttleType = AccessTools.TypeByName("Fortified.RoyalTitlePermitWorker_CallShuttle_Custom");
            if (customShuttleType == null)
                return false;

            customShuttleFactionField = AccessTools.Field(customShuttleType, "calledFaction");
            customShuttleCallMethod = AccessTools.Method(customShuttleType, "CallShuttle", new[] { typeof(IntVec3) });
            if (customShuttleFactionField == null || customShuttleCallMethod == null)
                return false;

            customShuttleActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitCustomShuttleAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(customShuttleActionId))
                return false;

            harmony.Patch(customShuttleCallMethod,
                prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(CustomShuttle_Prefix)));
            return true;
        }

        private static bool CustomShuttle_Prefix(object __instance, IntVec3 landingCell)
        {
            return RelayTargetedCellPermit(__instance, customShuttleFactionField, customShuttleActionId, landingCell, "CustomShuttle permit");
        }

        private static bool FortifiedPermitCustomShuttleAction(Pawn caller, Map map, Faction calledFaction, RoyalTitlePermitDef permitDef, bool free, IntVec3 cell)
        {
            return ExecuteTargetedCellPermit(customShuttleType, customShuttleFactionField, null, customShuttleCallMethod, caller, map, calledFaction, permitDef, free, cell);
        }

        private static bool InstallMechJoinPermit(Harmony harmony)
        {
            mechJoinType = AccessTools.TypeByName("Fortified.RoyalTitlePermitWorker_MechJoin");
            if (mechJoinType == null)
                return false;

            mechJoinFactionField = AccessTools.Field(mechJoinType, "faction");
            mechJoinMechanitorField = AccessTools.Field(mechJoinType, "mechanitor");
            mechJoinCallPawnMethod = AccessTools.Method(mechJoinType, "CallPawn", new[] { typeof(IntVec3) });
            mechJoinCaravanMethod = AccessTools.Method(mechJoinType, "CallPawnToCaravan", new[] { typeof(Pawn), typeof(Faction), typeof(bool) });
            if (mechJoinFactionField == null || mechJoinMechanitorField == null || mechJoinCallPawnMethod == null || mechJoinCaravanMethod == null)
                return false;

            mechJoinActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitMechJoinAction), 1, ActionPolicy.CancelNullArguments);
            mechJoinCaravanActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitMechJoinCaravanAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(mechJoinActionId) || string.IsNullOrEmpty(mechJoinCaravanActionId))
                return false;

            harmony.Patch(mechJoinCallPawnMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(MechJoin_CallPawn_Prefix)));
            harmony.Patch(mechJoinCaravanMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(MechJoin_Caravan_Prefix)));
            return true;
        }

        private static bool MechJoin_CallPawn_Prefix(object __instance, IntVec3 cell)
        {
            return RelayTargetedCellPermit(__instance, mechJoinFactionField, mechJoinActionId, cell, "MechJoin permit");
        }

        private static bool MechJoin_Caravan_Prefix(object __instance, Pawn caller, Faction faction, bool free)
        {
            return RelayCaravanPermit(__instance, mechJoinCaravanActionId, caller, faction, free, "MechJoin caravan permit");
        }

        private static bool FortifiedPermitMechJoinAction(Pawn caller, Map map, Faction faction, RoyalTitlePermitDef permitDef, bool free, IntVec3 cell)
        {
            return ExecuteTargetedCellPermit(mechJoinType, mechJoinFactionField, mechJoinMechanitorField, mechJoinCallPawnMethod, caller, map, faction, permitDef, free, cell);
        }

        private static bool FortifiedPermitMechJoinCaravanAction(Pawn caller, Faction faction, RoyalTitlePermitDef permitDef, bool free)
        {
            return ExecuteCaravanPermit(mechJoinType, mechJoinCaravanMethod, caller, faction, permitDef, free);
        }

        private static bool InstallPawnJoinPermit(Harmony harmony)
        {
            pawnJoinType = AccessTools.TypeByName("Fortified.RoyalTitlePermitWorker_PawnJoin");
            if (pawnJoinType == null)
                return false;

            pawnJoinFactionField = AccessTools.Field(pawnJoinType, "faction");
            pawnJoinCallPawnMethod = AccessTools.Method(pawnJoinType, "CallPawn", new[] { typeof(IntVec3) });
            pawnJoinCaravanMethod = AccessTools.Method(pawnJoinType, "CallPawnToCaravan", new[] { typeof(Pawn), typeof(Faction), typeof(bool) });
            if (pawnJoinFactionField == null || pawnJoinCallPawnMethod == null || pawnJoinCaravanMethod == null)
                return false;

            pawnJoinActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitPawnJoinAction), 1, ActionPolicy.CancelNullArguments);
            pawnJoinCaravanActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitPawnJoinCaravanAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(pawnJoinActionId) || string.IsNullOrEmpty(pawnJoinCaravanActionId))
                return false;

            harmony.Patch(pawnJoinCallPawnMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(PawnJoin_CallPawn_Prefix)));
            harmony.Patch(pawnJoinCaravanMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(PawnJoin_Caravan_Prefix)));
            return true;
        }

        private static bool PawnJoin_CallPawn_Prefix(object __instance, IntVec3 cell)
        {
            return RelayTargetedCellPermit(__instance, pawnJoinFactionField, pawnJoinActionId, cell, "PawnJoin permit");
        }

        private static bool PawnJoin_Caravan_Prefix(object __instance, Pawn caller, Faction faction, bool free)
        {
            return RelayCaravanPermit(__instance, pawnJoinCaravanActionId, caller, faction, free, "PawnJoin caravan permit");
        }

        private static bool FortifiedPermitPawnJoinAction(Pawn caller, Map map, Faction faction, RoyalTitlePermitDef permitDef, bool free, IntVec3 cell)
        {
            return ExecuteTargetedCellPermit(pawnJoinType, pawnJoinFactionField, null, pawnJoinCallPawnMethod, caller, map, faction, permitDef, free, cell);
        }

        private static bool FortifiedPermitPawnJoinCaravanAction(Pawn caller, Faction faction, RoyalTitlePermitDef permitDef, bool free)
        {
            return ExecuteCaravanPermit(pawnJoinType, pawnJoinCaravanMethod, caller, faction, permitDef, free);
        }

        private static bool InstallTraderPermit(Harmony harmony)
        {
            traderPermitType = AccessTools.TypeByName("Fortified.RoyalTitlePermitWorker_Trader");
            if (traderPermitType == null)
                return false;

            traderDoEffectMethod = AccessTools.Method(traderPermitType, "DoEffect", new[] { typeof(Pawn), typeof(Faction), typeof(bool) });
            if (traderDoEffectMethod == null)
                return false;

            traderPermitActionId = Multiplayer.RegisterAction(
                typeof(FortifiedAndExosuitSync), nameof(FortifiedPermitTraderAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(traderPermitActionId))
                return false;

            harmony.Patch(traderDoEffectMethod, prefix: new HarmonyMethod(typeof(FortifiedAndExosuitSync), nameof(TraderPermit_Prefix)));
            return true;
        }

        private static bool TraderPermit_Prefix(object __instance, Pawn caller, Faction faction, bool free)
        {
            return RelayCaravanPermit(__instance, traderPermitActionId, caller, faction, free, "Trader permit");
        }

        private static bool FortifiedPermitTraderAction(Pawn caller, Faction faction, RoyalTitlePermitDef permitDef, bool free)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || caller == null || faction == null || permitDef == null || caller.MapHeld == null)
                return false;

            if (Multiplayer.ControlRefusal(player, caller).Length > 0)
                return false;

            object worker = Activator.CreateInstance(traderPermitType);
            permitDefField.SetValue(worker, permitDef);

            using (Multiplayer.ColonyScope(caller.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                LifterAndPermitSync.ValidatePermit(traderPermitType, caller, faction, permitDef, free);
                runningHostPermit = true;
                try
                {
                    traderDoEffectMethod.Invoke(worker, new object[] { caller, faction, free });
                }
                finally
                {
                    runningHostPermit = false;
                }
            }

            return true;
        }

        private static bool RelayTargetedCellPermit(object worker, FieldInfo factionField, string actionId, IntVec3 cell, string label)
        {
            if (runningHostPermit || !Multiplayer.InSession || Multiplayer.IsHost || worker == null)
                return true;

            var caller = permitCallerField?.GetValue(worker) as Pawn;
            var map = permitMapField?.GetValue(worker) as Map;
            var faction = factionField?.GetValue(worker) as Faction;
            var permitDef = permitDefField?.GetValue(worker) as RoyalTitlePermitDef;
            bool free = permitFreeField != null && (bool)permitFreeField.GetValue(worker);

            if (caller == null || map == null || faction == null || permitDef == null)
                return true;

            Multiplayer.RequestAction(actionId, 1, new object[] { caller, map, faction, permitDef, free, cell },
                (status, _, reason) => LogReject(label, status, reason));
            return false;
        }

        private static bool RelayCaravanPermit(object worker, string actionId, Pawn caller, Faction faction, bool free, string label)
        {
            if (runningHostPermit || !Multiplayer.InSession || Multiplayer.IsHost || worker == null)
                return true;

            var permitDef = permitDefField?.GetValue(worker) as RoyalTitlePermitDef;
            if (caller == null || faction == null || permitDef == null)
                return true;

            Multiplayer.RequestAction(actionId, 1, new object[] { caller, faction, permitDef, free },
                (status, _, reason) => LogReject(label, status, reason));
            return false;
        }

        private static bool ExecuteTargetedCellPermit(
            Type workerType,
            FieldInfo factionField,
            FieldInfo mechanitorField,
            MethodInfo invokeMethod,
            Pawn caller,
            Map map,
            Faction faction,
            RoyalTitlePermitDef permitDef,
            bool free,
            IntVec3 cell)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || caller == null || map == null || faction == null || permitDef == null)
                return false;

            if (!caller.Spawned || caller.Map != map || !cell.InBounds(map) || Multiplayer.ControlRefusal(player, caller).Length > 0)
                return false;

            object worker = Activator.CreateInstance(workerType);
            permitCallerField.SetValue(worker, caller);
            permitMapField.SetValue(worker, map);
            permitDefField.SetValue(worker, permitDef);
            permitFreeField.SetValue(worker, free);
            factionField.SetValue(worker, faction);
            mechanitorField?.SetValue(worker, caller);

            using (Multiplayer.ColonyScope(caller.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                LifterAndPermitSync.ValidatePermit(workerType, caller, faction, permitDef, free);
                if (workerType == customShuttleType)
                {
                    LifterAndPermitSync.ValidateLanding((RoyalTitlePermitWorker_Targeted)worker, caller, map, faction, permitDef, cell);
                }
                else
                {
                    float range = permitDef.royalAid.targetingRange;
                    if (faction.HostileTo(Faction.OfPlayer) || cell.Fogged(map) || !cell.Walkable(map)
                        || (range > 0f && cell.DistanceTo(caller.Position) > range)
                        || !((RoyalTitlePermitWorker_Targeted)worker).ValidateTarget(cell, false))
                        throw new InvalidOperationException("The reinforcement target is no longer available.");
                }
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

        private static bool ExecuteCaravanPermit(Type workerType, MethodInfo invokeMethod, Pawn caller, Faction faction, RoyalTitlePermitDef permitDef, bool free)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || caller == null || faction == null || permitDef == null)
                return false;

            if (CaravanUtility.GetCaravan(caller) == null || Multiplayer.ControlRefusal(player, caller).Length > 0)
                return false;

            object worker = Activator.CreateInstance(workerType);
            permitDefField.SetValue(worker, permitDef);

            using (Multiplayer.ColonyScope(caller.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                LifterAndPermitSync.ValidatePermit(workerType, caller, faction, permitDef, free, caravan: true);
                runningHostPermit = true;
                try
                {
                    invokeMethod.Invoke(worker, new object[] { caller, faction, free });
                }
                finally
                {
                    runningHostPermit = false;
                }
            }

            return true;
        }

        private static void LogReject(string label, ActionStatus status, string reason)
        {
            if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                Log.Warning($"[MPCompat_DeadManSwitch] {label} rejected: {reason}");
        }
    }
}
