using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.colonistportrait";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.ColonistPortrait";
        private const int MaxBatchPawns = 256;

        private static readonly string[] LocalGroupFields =
        {
            "groups",
            "hiddenPawns",
            "ungroupedAt",
            "titleColors",
            "foldedFrames",
            "nextId",
            "titleColorOf"
        };

        private static string setDraftedBatchActionId;

        private static FieldInfo groupMembersField;
        private static FieldInfo sectionItemsField;
        private static FieldInfo itemIconField;
        private static FieldInfo itemActionField;
        private static PropertyInfo draftTexProp;
        private static FieldInfo draftTexField;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 5)
                return;

            Type colonistGroupsType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.ColonistGroups");
            Type barMenusType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.BarMenus");
            Type colonistGroupType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.ColonistGroup");
            Type colonistWidgetsType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.ColonistWidgets");
            Type choiceSectionType = AccessTools.TypeByName("UIRethemed.Core.ChoiceSection");
            Type choiceItemType = AccessTools.TypeByName("UIRethemed.Core.ChoiceItem");

            if (colonistGroupsType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            foreach (string fieldName in LocalGroupFields)
            {
                string res = Multiplayer.RegisterLocalField(colonistGroupsType, fieldName);
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning($"[MPCompat_LfsColonistPortrait] Could not mark {fieldName} local: {res}");
                }
            }

            RegisterLocalWindow("UIRethemed.ColonistPortrait.GroupNameWindow");
            RegisterLocalWindow("UIRethemed.ColonistPortrait.GroupIconPicker");

            if (barMenusType == null || colonistGroupType == null || colonistWidgetsType == null
                || choiceSectionType == null || choiceItemType == null)
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] Group menu types missing; draft batch relay was not installed.");
                return;
            }

            groupMembersField = AccessTools.Field(colonistGroupType, "members");
            sectionItemsField = AccessTools.Field(choiceSectionType, "items");
            itemIconField = AccessTools.Field(choiceItemType, "icon");
            itemActionField = AccessTools.Field(choiceItemType, "action");
            draftTexProp = AccessTools.Property(colonistWidgetsType, "DraftTex");
            draftTexField = AccessTools.Field(colonistWidgetsType, "DraftTex");

            MethodInfo groupSections = AccessTools.Method(barMenusType, "GroupSections", new[] { colonistGroupType, typeof(Map) });
            MethodInfo looseSections = AccessTools.Method(barMenusType, "LooseSections", new[] { typeof(List<Pawn>), typeof(Map), typeof(string) });

            if (groupMembersField == null || sectionItemsField == null || itemIconField == null || itemActionField == null
                || (draftTexProp == null && draftTexField == null)
                || (groupSections == null && looseSections == null))
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] Expected BarMenus/ChoiceItem members missing; draft batch relay was not installed.");
                return;
            }

            if (!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)))
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] ControlRefusal unavailable; draft batch relay was not installed.");
                return;
            }

            setDraftedBatchActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(SetDraftedBatchAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(setDraftedBatchActionId))
            {
                Log.Error("[MPCompat_LfsColonistPortrait] Failed to register SetDraftedBatchAction.");
                return;
            }

            var harmony = new Harmony(HarmonyId);
            if (groupSections != null)
            {
                harmony.Patch(groupSections, postfix: new HarmonyMethod(typeof(Startup), nameof(GroupSections_Postfix)));
            }
            if (looseSections != null)
            {
                harmony.Patch(looseSections, postfix: new HarmonyMethod(typeof(Startup), nameof(LooseSections_Postfix)));
            }

            Log.Message("[MPCompat_LfsColonistPortrait] Local group state, window rules, and draft batch relay installed.");
        }

        private static void RegisterLocalWindow(string typeName)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null || type.IsAbstract || !typeof(Window).IsAssignableFrom(type))
                return;

            string res = Multiplayer.RegisterWindowRule(type, "local");
            if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            {
                Log.Warning($"[MPCompat_LfsColonistPortrait] Failed to register local window rule for {typeName}: {res}");
            }
        }

        private static Texture GetDraftTex()
        {
            if (draftTexProp != null)
                return draftTexProp.GetValue(null, null) as Texture;
            return draftTexField?.GetValue(null) as Texture;
        }

        private static void SetDraftedBatchAction(string pawnIdsCsv, bool drafted)
        {
            int playerSlot = Multiplayer.CurrentPlayer;
            MpPlayer caller = Multiplayer.Players.FirstOrDefault(p => p.Slot == playerSlot);
            if (caller != null && caller.IsSpectator)
                throw new InvalidOperationException("Spectators cannot draft colonists.");

            if (string.IsNullOrWhiteSpace(pawnIdsCsv))
                throw new InvalidOperationException("No pawns specified.");

            string[] parts = pawnIdsCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Length > MaxBatchPawns)
                throw new InvalidOperationException("Invalid pawn batch size.");

            var wantedIds = new HashSet<int>();
            foreach (string part in parts)
            {
                if (int.TryParse(part.Trim(), out int id))
                {
                    wantedIds.Add(id);
                }
            }

            if (wantedIds.Count == 0)
                throw new InvalidOperationException("No valid pawn IDs provided.");

            int updated = 0;
            int refused = 0;
            string lastRefusal = null;

            foreach (Map map in Find.Maps)
            {
                if (map?.mapPawns == null)
                    continue;

                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                {
                    if (pawn == null || !wantedIds.Contains(pawn.thingIDNumber))
                        continue;

                    string refusal = Multiplayer.ControlRefusal(playerSlot, pawn);
                    if (refusal.Length != 0)
                    {
                        refused++;
                        lastRefusal = refusal;
                        continue;
                    }

                    if (!pawn.Spawned || pawn.Dead || pawn.Downed || pawn.drafter == null)
                        continue;

                    using (Multiplayer.ColonyScope(pawn.Faction))
                    {
                        pawn.drafter.Drafted = drafted;
                    }
                    updated++;
                }
            }

            if (updated == 0 && refused > 0)
                throw new InvalidOperationException(lastRefusal ?? "You cannot control any of those colonists.");
        }

        private static void GroupSections_Postfix(object group, object __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || group == null || __result == null)
                return;

            var members = groupMembersField.GetValue(group) as List<Pawn>;
            RewriteDraftAction(__result, members);
        }

        private static void LooseSections_Postfix(List<Pawn> pawns, object __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || pawns == null || __result == null)
                return;

            RewriteDraftAction(__result, pawns);
        }

        private static void RewriteDraftAction(object sectionsObj, List<Pawn> sourcePawns)
        {
            if (!(sectionsObj is IList sections) || sourcePawns == null)
                return;

            Texture draftTex = GetDraftTex();
            if (draftTex == null)
                return;

            List<Pawn> present = sourcePawns
                .Where(p => p != null && p.Spawned && !p.Dead && p.drafter != null && !p.Downed)
                .ToList();

            if (present.Count == 0)
                return;

            bool targetDrafted = !present.Any(p => p.Drafted);

            foreach (object section in sections)
            {
                if (section == null)
                    continue;

                if (!(sectionItemsField.GetValue(section) is IList items))
                    continue;

                foreach (object item in items)
                {
                    if (item == null)
                        continue;

                    var icon = itemIconField.GetValue(item) as Texture;
                    if (!ReferenceEquals(icon, draftTex))
                        continue;

                    if (itemActionField.GetValue(item) == null)
                        continue;

                    itemActionField.SetValue(item, (Action)(() => RequestBatchDraft(present, targetDrafted)));
                    return;
                }
            }
        }

        private static void RequestBatchDraft(List<Pawn> present, bool targetDrafted)
        {
            int localSlot = Multiplayer.LocalPlayer;
            List<int> ids = present
                .Where(p => p != null && !p.Dead && p.Spawned && Multiplayer.CanControl(localSlot, p))
                .Select(p => p.thingIDNumber)
                .Distinct()
                .Take(MaxBatchPawns)
                .ToList();

            if (ids.Count == 0)
                return;

            string csv = string.Join(",", ids);
            Multiplayer.RequestAction(
                setDraftedBatchActionId,
                1,
                new object[] { csv, targetDrafted },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        Log.Warning("[MPCompat_LfsColonistPortrait] Group draft action refused: " + reason);
                    }
                });
        }
    }
}
