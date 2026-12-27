using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_DeadManSwitch
{
    internal static class DmsGameplaySync
    {
        private static string supplyAutoDesignateActionId;
        private static string supplyDeliverActionId;
        private static string selectRaidGroupActionId;
        private static string blastScannerIgniteActionId;
        private static string deviantExtraditionActionId;
        private static string renounceOccultechActionId;

        private static MethodInfo supplyAutoDesignateMethod;
        private static MethodInfo supplyDeliverMethod;

        private static Type selectableRaidGroupType;
        private static FieldInfo raidGroupSelectedField;
        private static FieldInfo raidGroupActivatedField;
        private static PropertyInfo raidGroupPropsProp;
        private static FieldInfo raidGroupListField;
        private static FieldInfo raidGroupLabelKeyField;
        private static PropertyInfo raidGroupLockReasonProp;

        private static MethodInfo blastIgniteMethod;
        private static PropertyInfo blastCanIgniteProp;

        private static Type extraditionDemandType;
        private static MethodInfo extraditionDecideMethod;
        private static FieldInfo extraditionDeviantField;
        private static PropertyInfo questPartStateProp;
        private static MethodInfo questForPlayer, questScope, separateQuestActive;

        private static MethodInfo renounceAllMethod;
        private static MethodInfo heldProjectsMethod;
        private static PropertyInfo sanctionComponent;
        private static PropertyInfo permanentHostile;
        private static PropertyInfo harboredDeviant;
        private static PropertyInfo fleet;
        private static FieldInfo diaOptionTextField;

        [ThreadStatic]
        private static bool runningHostSupplyAction;

        [ThreadStatic]
        private static bool runningHostBlast;

        [ThreadStatic]
        private static bool runningHostExtradition;

        public static string Install(Harmony harmony, bool hasDms)
        {
            if (!hasDms)
                return "dmsGameplay=skipped";

            bool supplyOk = InstallSupplyPodSync(harmony);
            bool raidGroupOk = InstallSelectableRaidGroupSync(harmony);
            bool blastOk = InstallBlastScannerSync(harmony);
            bool extraditionOk = InstallExtraditionSync(harmony);
            bool renounceOk = InstallOccultechRenounceSync(harmony);

            return $"supplyPod={supplyOk}, raidGroup={raidGroupOk}, blastScanner={blastOk}, extradition={extraditionOk}, renounce={renounceOk}";
        }

        private static bool InstallSupplyPodSync(Harmony harmony)
        {
            Type supplyType = AccessTools.TypeByName("DMS.CompSupplyRequest");
            if (supplyType == null)
                return false;

            supplyAutoDesignateMethod = AccessTools.Method(supplyType, "AutoDesignate", Type.EmptyTypes);
            supplyDeliverMethod = AccessTools.Method(supplyType, "Deliver", Type.EmptyTypes);
            if (supplyAutoDesignateMethod == null || supplyDeliverMethod == null)
                return false;

            supplyAutoDesignateActionId = Multiplayer.RegisterAction(
                typeof(DmsGameplaySync),
                nameof(DmsSupplyPodAutoDesignateAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            supplyDeliverActionId = Multiplayer.RegisterAction(
                typeof(DmsGameplaySync),
                nameof(DmsSupplyPodDeliverAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(supplyAutoDesignateActionId) || string.IsNullOrEmpty(supplyDeliverActionId))
                return false;

            harmony.Patch(supplyAutoDesignateMethod,
                prefix: new HarmonyMethod(typeof(DmsGameplaySync), nameof(SupplyAutoDesignate_Prefix)));
            harmony.Patch(supplyDeliverMethod,
                prefix: new HarmonyMethod(typeof(DmsGameplaySync), nameof(SupplyDeliver_Prefix)));
            return true;
        }

        private static bool SupplyAutoDesignate_Prefix(ThingComp __instance)
        {
            return RelaySupplyAction(__instance, supplyAutoDesignateActionId, "auto-designate");
        }

        private static bool SupplyDeliver_Prefix(ThingComp __instance)
        {
            return RelaySupplyAction(__instance, supplyDeliverActionId, "deliver");
        }

        private static bool RelaySupplyAction(ThingComp comp, string actionId, string label)
        {
            if (runningHostSupplyAction || !Multiplayer.InSession || Multiplayer.IsHost || comp == null)
                return true;

            Multiplayer.RequestAction(
                actionId,
                1,
                new object[] { comp },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning($"[MPCompat_DeadManSwitch] Supply pod {label} rejected: {reason}");
                });
            return false;
        }

        private static bool DmsSupplyPodAutoDesignateAction(ThingComp comp)
        {
            return ExecuteSupplyActionOnHost(comp, supplyAutoDesignateMethod);
        }

        private static bool DmsSupplyPodDeliverAction(ThingComp comp)
        {
            return ExecuteSupplyActionOnHost(comp, supplyDeliverMethod);
        }

        private static bool ExecuteSupplyActionOnHost(ThingComp comp, MethodInfo method)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || comp?.parent == null)
                return false;

            if (Multiplayer.ControlRefusal(player, comp.parent).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(comp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostSupplyAction = true;
                try
                {
                    method.Invoke(comp, Array.Empty<object>());
                }
                finally
                {
                    runningHostSupplyAction = false;
                }
            }

            return true;
        }

        private static bool InstallSelectableRaidGroupSync(Harmony harmony)
        {
            selectableRaidGroupType = AccessTools.TypeByName("DMS.CompSelectableRaidGroup");
            Type propsType = AccessTools.TypeByName("DMS.CompProperties_SelectableRaidGroup");
            Type optionType = AccessTools.TypeByName("DMS.RaidGroupOption");
            if (selectableRaidGroupType == null || propsType == null || optionType == null)
                return false;

            MethodInfo getGizmos = AccessTools.Method(selectableRaidGroupType, "CompGetGizmosExtra", Type.EmptyTypes);
            raidGroupSelectedField = AccessTools.Field(selectableRaidGroupType, "selected");
            raidGroupActivatedField = AccessTools.Field(selectableRaidGroupType, "activated");
            raidGroupPropsProp = AccessTools.Property(selectableRaidGroupType, "Props");
            raidGroupListField = AccessTools.Field(propsType, "groups");
            raidGroupLabelKeyField = AccessTools.Field(optionType, "labelKey");
            raidGroupLockReasonProp = AccessTools.Property(optionType, "ResearchLockReason");

            if (getGizmos == null
                || raidGroupSelectedField == null
                || raidGroupActivatedField == null
                || raidGroupPropsProp == null
                || raidGroupListField == null
                || raidGroupLabelKeyField == null
                || raidGroupLockReasonProp == null)
            {
                return false;
            }

            selectRaidGroupActionId = Multiplayer.RegisterAction(
                typeof(DmsGameplaySync),
                nameof(DmsSelectRaidGroupAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(selectRaidGroupActionId))
                return false;

            harmony.Patch(getGizmos,
                postfix: new HarmonyMethod(typeof(DmsGameplaySync), nameof(SelectableRaidGroup_GetGizmos_Postfix)));
            return true;
        }

        private static void SelectableRaidGroup_GetGizmos_Postfix(ThingComp __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null || __result == null)
                return;

            var wrapped = new List<Gizmo>();
            foreach (Gizmo gizmo in __result)
            {
                if (gizmo is Command_Action cmd && cmd.action != null && IsRaidGroupAction(cmd.action))
                {
                    ThingComp comp = __instance;
                    cmd.action = () => OpenSyncedRaidGroupMenu(comp);
                }

                wrapped.Add(gizmo);
            }

            __result = wrapped;
        }

        private static bool IsRaidGroupAction(Action action)
        {
            Type declType = action.Method?.DeclaringType;
            if (declType == null || selectableRaidGroupType == null)
                return false;

            if (declType == selectableRaidGroupType || declType.DeclaringType == selectableRaidGroupType)
                return true;

            return declType.FullName != null
                && selectableRaidGroupType.FullName != null
                && declType.FullName.StartsWith(selectableRaidGroupType.FullName + "+", StringComparison.Ordinal);
        }

        private static void OpenSyncedRaidGroupMenu(ThingComp comp)
        {
            object props = raidGroupPropsProp.GetValue(comp);
            var groups = props != null ? raidGroupListField.GetValue(props) as IList : null;
            if (groups == null)
                return;

            var options = new List<FloatMenuOption>();
            for (int i = 0; i < groups.Count; i++)
            {
                int index = i;
                object opt = groups[i];
                if (opt == null)
                    continue;

                var labelKey = raidGroupLabelKeyField.GetValue(opt) as string;
                var lockReason = raidGroupLockReasonProp.GetValue(opt) as string;
                string label = string.IsNullOrEmpty(labelKey) ? $"#{index}" : labelKey.Translate().ToString();

                if (lockReason == null)
                {
                    options.Add(new FloatMenuOption(label, () =>
                    {
                        Multiplayer.RequestAction(
                            selectRaidGroupActionId,
                            1,
                            new object[] { comp, index },
                            (status, _, reason) =>
                            {
                                if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                                    Log.Warning("[MPCompat_DeadManSwitch] Raid group selection rejected: " + reason);
                            });
                    }));
                }
                else
                {
                    options.Add(new FloatMenuOption($"{label} ({lockReason})", null));
                }
            }

            if (options.Count > 0)
                Find.WindowStack.Add(new FloatMenu(options));
        }

        private static bool DmsSelectRaidGroupAction(ThingComp comp, int index)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || comp?.parent == null)
                return false;

            if (Multiplayer.ControlRefusal(player, comp.parent).Length > 0)
                return false;

            if ((bool)raidGroupActivatedField.GetValue(comp))
                return false;

            using (Multiplayer.ColonyScope(comp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                object props = raidGroupPropsProp.GetValue(comp);
                var groups = props != null ? raidGroupListField.GetValue(props) as IList : null;
                if (groups == null || index < 0 || index >= groups.Count)
                    return false;

                object opt = groups[index];
                if (opt == null || raidGroupLockReasonProp.GetValue(opt) != null)
                    return false;

                raidGroupSelectedField.SetValue(comp, index);
            }

            return true;
        }

        private static bool InstallBlastScannerSync(Harmony harmony)
        {
            Type scannerType = AccessTools.TypeByName("DMS.CompBlastScanner");
            if (scannerType == null)
                return false;

            blastIgniteMethod = AccessTools.Method(scannerType, "Ignite", Type.EmptyTypes);
            blastCanIgniteProp = AccessTools.Property(scannerType, "CanIgnite");
            if (blastIgniteMethod == null || blastCanIgniteProp == null)
                return false;

            blastScannerIgniteActionId = Multiplayer.RegisterAction(
                typeof(DmsGameplaySync),
                nameof(DmsBlastScannerIgniteAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(blastScannerIgniteActionId))
                return false;

            harmony.Patch(blastIgniteMethod,
                prefix: new HarmonyMethod(typeof(DmsGameplaySync), nameof(BlastIgnite_Prefix)));
            return true;
        }

        private static bool BlastIgnite_Prefix(ThingComp __instance)
        {
            if (runningHostBlast || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            Multiplayer.RequestAction(
                blastScannerIgniteActionId,
                1,
                new object[] { __instance },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Blast scanner ignite rejected: " + reason);
                });
            return false;
        }

        private static bool DmsBlastScannerIgniteAction(ThingComp comp)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || comp?.parent == null)
                return false;

            if (Multiplayer.ControlRefusal(player, comp.parent).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(comp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                var canIgnite = (AcceptanceReport)blastCanIgniteProp.GetValue(comp);
                if (!canIgnite.Accepted)
                    return false;

                runningHostBlast = true;
                try
                {
                    blastIgniteMethod.Invoke(comp, Array.Empty<object>());
                }
                finally
                {
                    runningHostBlast = false;
                }
            }

            return true;
        }

        private static bool InstallExtraditionSync(Harmony harmony)
        {
            extraditionDemandType = AccessTools.TypeByName("DMS.QuestPart_DeviantExtraditionDemand");
            if (extraditionDemandType == null)
                return false;

            extraditionDecideMethod = AccessTools.Method(extraditionDemandType, "Decide", new[] { typeof(bool) });
            extraditionDeviantField = AccessTools.Field(extraditionDemandType, "deviant");
            questPartStateProp = AccessTools.Property(typeof(QuestPartActivable), "State");
            questForPlayer = AccessTools.Method("ColonyTogether.ColonyQuests:ForPlayer", new[] { typeof(Quest), typeof(int) });
            questScope = AccessTools.Method("ColonyTogether.ColonyQuests:For", new[] { typeof(Quest) });
            separateQuestActive = AccessTools.PropertyGetter("ColonyTogether.ColonyFactions:Active");
            if (extraditionDecideMethod == null || questPartStateProp == null || questForPlayer == null || questScope == null || separateQuestActive == null)
                return false;

            deviantExtraditionActionId = Multiplayer.RegisterAction(
                typeof(DmsGameplaySync),
                nameof(DmsDeviantExtraditionAction),
                version: 2,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(deviantExtraditionActionId) || Startup.IsRefused(deviantExtraditionActionId))
                return false;

            harmony.Patch(extraditionDecideMethod,
                prefix: new HarmonyMethod(typeof(DmsGameplaySync), nameof(ExtraditionDecide_Prefix)));
            return true;
        }

        private static bool ExtraditionDecide_Prefix(QuestPart __instance, bool extradite)
        {
            if (runningHostExtradition || !Multiplayer.InSession || Multiplayer.IsHost || __instance?.quest == null)
                return true;

            Multiplayer.RequestAction(
                deviantExtraditionActionId,
                2,
                new object[] { __instance.quest, extradite },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Deviant extradition decision rejected: " + reason);
                });
            return false;
        }

        private static bool DmsDeviantExtraditionAction(Quest quest, bool extradite)
        {
            int player = Multiplayer.CurrentPlayer;
            if (!Multiplayer.IsHost || Multiplayer.Player(player) == null || Startup.IsSpectator(player) || quest == null ||
                questForPlayer.Invoke(null, new object[] { quest, player }) is not true)
                return false;

            QuestPart targetPart = null;
            List<QuestPart> parts = quest.PartsListForReading;
            for (int i = 0; i < parts.Count; i++)
            {
                QuestPart part = parts[i];
                if (part != null && extraditionDemandType.IsInstanceOfType(part))
                {
                    var state = (QuestPartState)questPartStateProp.GetValue(part);
                    if (state == QuestPartState.Enabled)
                    {
                        targetPart = part;
                        break;
                    }
                }
            }

            if (targetPart == null)
                return false;

            var deviant = extraditionDeviantField?.GetValue(targetPart) as Pawn;
            Faction scopeFaction = (deviant?.Faction != null && deviant.Faction.IsPlayer)
                ? deviant.Faction
                : Faction.OfPlayer;

            // Native quest ownership is authoritative; a quest subject may now be
            // away in another colony, dead or held in custody. Never decide
            // another colony's demand using the host's fallback faction.
            using (var ownerScope = questScope.Invoke(null, new object[] { quest }) as IDisposable)
            {
                if (separateQuestActive.Invoke(null, null) is true && ownerScope == null)
                    return false;
                using (ownerScope == null ? Multiplayer.ColonyScope(scopeFaction) : null)
                using (Multiplayer.MessagesFor(player))
                {
                    runningHostExtradition = true;
                    try
                    {
                        extraditionDecideMethod.Invoke(targetPart, new object[] { extradite });
                    }
                    finally
                    {
                        runningHostExtradition = false;
                    }
                }
            }

            return true;
        }

        private static bool InstallOccultechRenounceSync(Harmony harmony)
        {
            Type patchType = AccessTools.TypeByName("DMS.Patch_FactionDialogMaker_FactionDialogFor");
            Type sanctionType = AccessTools.TypeByName("DMS.OccultechSanctionUtility");
            if (patchType == null || sanctionType == null)
                return false;

            MethodInfo targetPostfix = AccessTools.Method(patchType, "Postfix", new[] { typeof(Pawn), typeof(Faction), typeof(DiaNode).MakeByRefType() });
            renounceAllMethod = AccessTools.Method(sanctionType, "RenounceAll", Type.EmptyTypes);
            heldProjectsMethod = AccessTools.Method(sanctionType, "HeldRenounceableProjects", Type.EmptyTypes);
            fleet = AccessTools.Property(sanctionType, "Fleet");
            Type compType = AccessTools.TypeByName("DMS.GameComponent_OccultechSanction");
            Type huntType = AccessTools.TypeByName("DMS.DeviantHuntUtility");
            if (compType == null || huntType == null)
                return false;
            sanctionComponent = AccessTools.Property(compType, "CompSafe");
            permanentHostile = AccessTools.Property(compType, "PermanentHostile");
            harboredDeviant = AccessTools.Property(huntType, "HarboredDeviant");
            if (heldProjectsMethod == null || fleet == null || sanctionComponent == null
                || permanentHostile == null || harboredDeviant == null)
                return false;
            diaOptionTextField = AccessTools.Field(typeof(DiaOption), "text");
            if (targetPostfix == null || renounceAllMethod == null || diaOptionTextField == null)
                return false;

            renounceOccultechActionId = Multiplayer.RegisterAction(
                typeof(DmsGameplaySync),
                nameof(DmsRenounceOccultechAction),
                version: 2,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(renounceOccultechActionId))
                return false;

            harmony.Patch(targetPostfix,
                postfix: new HarmonyMethod(typeof(DmsGameplaySync), nameof(FactionDialog_Postfix)));
            return true;
        }

        private static void FactionDialog_Postfix(Pawn __0, Faction __1, ref DiaNode __2)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __0 == null || __2?.options == null)
                return;

            string renounceText = "DMS_Occultech_RenounceOption".Translate().ToString();
            string acceptText = "DMS_Occultech_RenounceAccept".Translate().ToString();

            for (int i = 0; i < __2.options.Count; i++)
            {
                DiaOption opt = __2.options[i];
                if (opt == null || (diaOptionTextField.GetValue(opt) as string) != renounceText || opt.link?.options == null)
                    continue;

                for (int j = 0; j < opt.link.options.Count; j++)
                {
                    DiaOption child = opt.link.options[j];
                    if (child == null || (diaOptionTextField.GetValue(child) as string) != acceptText)
                        continue;

                    // Capture the same set used to render the confirmation, before the click.
                    Pawn negotiator = __0;
                    Faction faction = __1;
                    string confirmed = HeldProjectIds();
                    child.action = () =>
                    {
                        Multiplayer.RequestAction(
                            renounceOccultechActionId,
                            2,
                            new object[] { negotiator, faction, confirmed },
                            (status, _, reason) =>
                            {
                                if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                                    Log.Warning("[MPCompat_DeadManSwitch] Occultech renounce rejected: " + reason);
                            });
                    };
                }
            }
        }

        private static string HeldProjectIds()
        {
            var projects = (IEnumerable<ResearchProjectDef>)heldProjectsMethod.Invoke(null, null);
            return string.Join(",", projects.Select(p => p.defName).OrderBy(name => name, StringComparer.Ordinal));
        }

        private static bool DmsRenounceOccultechAction(Pawn negotiator, Faction faction, string confirmed)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || negotiator == null)
                return false;

            if (Multiplayer.ControlRefusal(player, negotiator).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(negotiator.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                object component = sanctionComponent.GetValue(null);
                if (faction == null || !ReferenceEquals(faction, fleet.GetValue(null))
                    || (component != null && permanentHostile.GetValue(component) is true)
                    || harboredDeviant.GetValue(null) != null || string.IsNullOrEmpty(confirmed)
                    || confirmed != HeldProjectIds())
                    throw new InvalidOperationException("Occultech eligibility or projects changed. Reopen the dialog.");

                var renounced = renounceAllMethod.Invoke(null, Array.Empty<object>()) as IList;
                if (renounced != null && renounced.Count > 0)
                {
                    Messages.Message(
                        "DMS_Occultech_RenouncedMessage".Translate(renounced.Count),
                        MessageTypeDefOf.NeutralEvent,
                        false);
                }
            }

            return true;
        }
    }
}
