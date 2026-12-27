using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace MPCompat_Achtung
{
    internal static class DraftOrderSync
    {
        internal const int MaxBatchPawns = 128; // ColonyTogether ModActionValues list limit.

        internal static bool ExceedsBatchLimit(int count)
        {
            if (count <= MaxBatchPawns)
                return false;
            Messages.Message($"Achtung orders are limited to {MaxBatchPawns} pawns in multiplayer. Select a smaller group.", MessageTypeDefOf.RejectInput, false);
            return true;
        }

        private static string setDraftStatusActionId;
        private static string cancelDraftingActionId;

        private static FieldInfo multiActionColonistField;
        private static FieldInfo multiActionDraftModeField;
        private static FieldInfo multiActionOptionField;
        private static FieldInfo colonistPawnField;
        private static FieldInfo colonistOriginalDraftField;
        private static FieldInfo draftedIntField;

        internal static void Install(Harmony harmony)
        {
            Type multiActionType = AccessTools.TypeByName("AchtungMod.MultiAction");
            Type colonistType = AccessTools.TypeByName("AchtungMod.Colonist");
            Type toolsType = AccessTools.TypeByName("AchtungMod.Tools");

            if (multiActionType == null || colonistType == null || toolsType == null)
            {
                Log.Warning("[MPCompat_Achtung] Expected AchtungMod draft/menu types missing; draft-state relay was not installed.");
                return;
            }

            multiActionColonistField = AccessTools.Field(multiActionType, "colonist");
            multiActionDraftModeField = AccessTools.Field(multiActionType, "draftMode");
            multiActionOptionField = AccessTools.Field(multiActionType, "option");
            colonistPawnField = AccessTools.Field(colonistType, "pawn");
            colonistOriginalDraftField = AccessTools.Field(colonistType, "originalDraftStatus");
            draftedIntField = AccessTools.Field(typeof(Pawn_DraftController), "draftedInt");

            MethodInfo getActionMethod = AccessTools.Method(multiActionType, "GetAction", Type.EmptyTypes);
            MethodInfo setDraftStatusMethod = AccessTools.Method(toolsType, "SetDraftStatus", new[] { typeof(Pawn), typeof(bool), typeof(bool) });
            MethodInfo cancelDraftingMethod = AccessTools.Method(toolsType, "CancelDrafting", new[] { typeof(List<>).MakeGenericType(colonistType) });

            if (multiActionColonistField == null || multiActionDraftModeField == null || multiActionOptionField == null
                || colonistPawnField == null || colonistOriginalDraftField == null || draftedIntField == null
                || getActionMethod == null || setDraftStatusMethod == null || cancelDraftingMethod == null)
            {
                Log.Warning("[MPCompat_Achtung] Expected AchtungMod draft/menu members missing; draft-state relay was not installed.");
                return;
            }

            setDraftStatusActionId = Multiplayer.RegisterAction(
                typeof(DraftOrderSync),
                nameof(SetDraftStatusAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            cancelDraftingActionId = Multiplayer.RegisterAction(
                typeof(DraftOrderSync),
                nameof(CancelDraftingAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (NativeOrders.Refused(setDraftStatusActionId) || NativeOrders.Refused(cancelDraftingActionId))
            {
                Log.Error("[MPCompat_Achtung] Failed to register draft-state host actions.");
                return;
            }

            harmony.Patch(getActionMethod, prefix: new HarmonyMethod(typeof(DraftOrderSync), nameof(MultiAction_GetAction_Prefix)));
            harmony.Patch(setDraftStatusMethod, prefix: new HarmonyMethod(typeof(DraftOrderSync), nameof(Tools_SetDraftStatus_Prefix)));
            harmony.Patch(cancelDraftingMethod, prefix: new HarmonyMethod(typeof(DraftOrderSync), nameof(Tools_CancelDrafting_Prefix)));
        }

        private static bool MultiAction_GetAction_Prefix(object __instance, ref Action __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            object colonist = multiActionColonistField.GetValue(__instance);
            var pawn = colonist != null ? colonistPawnField.GetValue(colonist) as Pawn : null;
            bool draftMode = (bool)multiActionDraftModeField.GetValue(__instance);
            var option = multiActionOptionField.GetValue(__instance) as FloatMenuOption;

            __result = () => ExecuteClientMultiAction(pawn, draftMode, option);
            return false;
        }

        private static void ExecuteClientMultiAction(Pawn pawn, bool targetDraft, FloatMenuOption option)
        {
            if (option == null || option.Disabled || option.action == null)
                return;

            if (pawn == null)
            {
                option.action();
                return;
            }

            bool currentlyDrafted = pawn.drafter != null && pawn.drafter.Drafted;
            if (currentlyDrafted == targetDraft)
            {
                option.action();
                return;
            }

            if (!Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn))
                return;

            Game sentGame = Current.Game;
            RequestSetDraftStatus(pawn, targetDraft, applied =>
            {
                if (!applied)
                    return;

                if (!ReferenceEquals(Current.Game, sentGame) || Current.ProgramState != ProgramState.Playing)
                    return;

                if (option.Disabled || option.action == null)
                    return;

                if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed)
                    return;

                Pawn_DraftController drafter = pawn.drafter;
                if (drafter == null)
                {
                    option.action();
                    return;
                }

                bool previousDrafted = (bool)draftedIntField.GetValue(drafter);
                draftedIntField.SetValue(drafter, targetDraft);
                try
                {
                    option.action();
                }
                finally
                {
                    draftedIntField.SetValue(drafter, previousDrafted);
                }
            });
        }

        private static bool Tools_SetDraftStatus_Prefix(Pawn pawn, bool drafted, bool localOnly, ref bool __result)
        {
            if (localOnly || !Multiplayer.InSession || Multiplayer.IsHost)
                return true;

            bool previous = pawn?.drafter != null && pawn.drafter.Drafted;
            __result = previous;

            if (pawn != null && previous != drafted && Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn))
            {
                RequestSetDraftStatus(pawn, drafted, null);
            }

            return false;
        }

        private static bool Tools_CancelDrafting_Prefix(object colonists)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;

            if (!(colonists is IList list) || list.Count == 0)
                return false;

            int localSlot = Multiplayer.LocalPlayer;
            var pawns = new List<Pawn>();
            var flags = new List<string>();
            bool gotDrafted = false;
            bool gotUndrafted = false;

            foreach (object entry in list)
            {
                if (entry == null)
                    continue;

                var pawn = colonistPawnField.GetValue(entry) as Pawn;
                if (pawn == null || !Multiplayer.CanControl(localSlot, pawn))
                    continue;

                bool originalDraft = (bool)colonistOriginalDraftField.GetValue(entry);
                bool currentDraft = pawn.drafter != null && pawn.drafter.Drafted;

                if (originalDraft && !currentDraft)
                    gotDrafted = true;
                if (!originalDraft && currentDraft)
                    gotUndrafted = true;

                pawns.Add(pawn);
                flags.Add(originalDraft ? "1" : "0");

                if (ExceedsBatchLimit(pawns.Count))
                    return false;
            }

            if (pawns.Count == 0)
                return false;

            if (gotDrafted)
                SoundDefOf.DraftOn.PlayOneShotOnCamera();
            if (gotUndrafted)
                SoundDefOf.DraftOff.PlayOneShotOnCamera();

            string flagsCsv = string.Join(",", flags);
            Multiplayer.RequestAction(
                cancelDraftingActionId,
                1,
                new object[] { pawns, flagsCsv },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        Log.Warning("[MPCompat_Achtung] Cancel drafting request refused: " + (reason ?? "no reason"));
                    }
                });

            return false;
        }

        private static void RequestSetDraftStatus(Pawn pawn, bool drafted, Action<bool> onDone)
        {
            if (string.IsNullOrEmpty(setDraftStatusActionId))
            {
                onDone?.Invoke(false);
                return;
            }

            Multiplayer.RequestAction(
                setDraftStatusActionId,
                1,
                new object[] { pawn, drafted },
                (status, value, reason) =>
                {
                    bool applied = status == ActionStatus.Completed && value is bool ok && ok;
                    if (!applied && (status == ActionStatus.Rejected || status == ActionStatus.Faulted))
                    {
                        Log.Warning("[MPCompat_Achtung] Draft status request refused: " + (reason ?? "no reason"));
                    }
                    onDone?.Invoke(applied);
                });
        }

        private static bool SetDraftStatusAction(Pawn pawn, bool drafted)
        {
            int player = Multiplayer.CurrentPlayer;
            MpPlayer caller = Multiplayer.Player(player);
            if (caller == null || caller.IsSpectator)
                return false;

            if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.drafter == null)
                return false;

            string refusal = Multiplayer.ControlRefusal(player, pawn);
            if (refusal.Length != 0)
            {
                string message = refusal;
                Multiplayer.AsPlayer(player, () => Messages.Message(message, MessageTypeDefOf.RejectInput, false));
                return false;
            }

            using (Multiplayer.ColonyScope(pawn.Faction))
            {
                if (pawn.drafter.Drafted != drafted)
                {
                    pawn.drafter.Drafted = drafted;
                }
            }

            return pawn.drafter.Drafted == drafted;
        }

        private static bool CancelDraftingAction(List<Pawn> pawns, string originalFlagsCsv)
        {
            int player = Multiplayer.CurrentPlayer;
            MpPlayer caller = Multiplayer.Player(player);
            if (caller == null || caller.IsSpectator)
                return false;

            if (pawns == null || pawns.Count == 0 || pawns.Count > MaxBatchPawns || string.IsNullOrEmpty(originalFlagsCsv))
                return false;

            string[] parts = originalFlagsCsv.Split(',');
            if (parts.Length != pawns.Count)
                return false;

            if (Array.Exists(parts, flag => flag != "0" && flag != "1"))
                return false;

            bool anyUpdated = false;
            for (int i = 0; i < pawns.Count; i++)
            {
                bool originalDraft = parts[i] == "1";
                Pawn pawn = pawns[i];
                if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.drafter == null)
                    continue;

                if (Multiplayer.ControlRefusal(player, pawn).Length != 0)
                    continue;

                using (Multiplayer.ColonyScope(pawn.Faction))
                {
                    bool before = pawn.drafter.Drafted;
                    if (before != originalDraft)
                    {
                        pawn.drafter.Drafted = originalDraft;
                        anyUpdated = true;
                    }

                    if (before == originalDraft)
                    {
                        pawn.mindState?.priorityWork?.Clear();
                        if (pawn.jobs?.curJob != null && pawn.jobs.IsCurrentJobPlayerInterruptible())
                        {
                            pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, true, true);
                        }
                        anyUpdated = true;
                    }
                }
            }

            return anyUpdated;
        }
    }
}
