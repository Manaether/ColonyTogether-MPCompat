using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    internal static class PortraitGroupSerializer
    {
        private const string HeaderPrefix = "v1|";

        private static Type colonistGroupType;
        private static Type titleColorType;

        private static Func<object> getCurrentFunc;
        private static Action changedAction;

        private static FieldInfo groupsField;
        private static FieldInfo hiddenPawnsField;
        private static FieldInfo ungroupedAtField;
        private static FieldInfo titleColorsField;
        private static FieldInfo foldedFramesField;
        private static FieldInfo nextIdField;
        private static FieldInfo titleColorOfField;

        private static FieldInfo groupIdField;
        private static FieldInfo groupNameField;
        private static FieldInfo groupIconField;
        private static FieldInfo groupColorField;
        private static FieldInfo groupCustomColorField;
        private static FieldInfo groupFoldedField;
        private static FieldInfo groupHiddenField;
        private static FieldInfo groupOwnFrameField;
        private static FieldInfo groupNameIconField;
        private static FieldInfo groupMembersField;

        private static FieldInfo titlePawnField;
        private static FieldInfo titleColorValueField;

        public static bool IsReady { get; private set; }

        public static void Init(Type colonistGroupsType, Type groupType, Type titleType)
        {
            IsReady = false;
            colonistGroupType = groupType;
            titleColorType = titleType;

            if (colonistGroupsType == null || groupType == null || titleType == null)
                return;

            MethodInfo nowGetter = AccessTools.PropertyGetter(colonistGroupsType, "Now");
            MethodInfo changedMethod = AccessTools.Method(colonistGroupsType, "Changed", Type.EmptyTypes);

            groupsField = AccessTools.Field(colonistGroupsType, "groups");
            hiddenPawnsField = AccessTools.Field(colonistGroupsType, "hiddenPawns");
            ungroupedAtField = AccessTools.Field(colonistGroupsType, "ungroupedAt");
            titleColorsField = AccessTools.Field(colonistGroupsType, "titleColors");
            foldedFramesField = AccessTools.Field(colonistGroupsType, "foldedFrames");
            nextIdField = AccessTools.Field(colonistGroupsType, "nextId");
            titleColorOfField = AccessTools.Field(colonistGroupsType, "titleColorOf");

            groupIdField = AccessTools.Field(groupType, "id");
            groupNameField = AccessTools.Field(groupType, "name");
            groupIconField = AccessTools.Field(groupType, "icon");
            groupColorField = AccessTools.Field(groupType, "color");
            groupCustomColorField = AccessTools.Field(groupType, "customColor");
            groupFoldedField = AccessTools.Field(groupType, "folded");
            groupHiddenField = AccessTools.Field(groupType, "hidden");
            groupOwnFrameField = AccessTools.Field(groupType, "ownFrame");
            groupNameIconField = AccessTools.Field(groupType, "nameIcon");
            groupMembersField = AccessTools.Field(groupType, "members");

            titlePawnField = AccessTools.Field(titleType, "pawn");
            titleColorValueField = AccessTools.Field(titleType, "color");

            if (nowGetter == null || changedMethod == null
                || groupsField == null || hiddenPawnsField == null || ungroupedAtField == null
                || titleColorsField == null || foldedFramesField == null || nextIdField == null
                || groupIdField == null || groupNameField == null || groupIconField == null
                || groupColorField == null || groupCustomColorField == null || groupFoldedField == null
                || groupHiddenField == null || groupOwnFrameField == null || groupNameIconField == null
                || groupMembersField == null || titlePawnField == null || titleColorValueField == null)
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] Expected ColonistGroups fields missing; persistence disabled.");
                return;
            }

            getCurrentFunc = (Func<object>)Delegate.CreateDelegate(typeof(Func<object>), nowGetter);
            changedAction = (Action)Delegate.CreateDelegate(typeof(Action), changedMethod);
            IsReady = true;
        }

        public static object GetCurrent()
        {
            return IsReady ? getCurrentFunc?.Invoke() : null;
        }

        public static void NotifyChanged()
        {
            if (IsReady)
            {
                changedAction?.Invoke();
            }
        }

        public static string Serialize(object colonistGroups)
        {
            if (!IsReady || colonistGroups == null)
                return null;

            int nextId = (int)nextIdField.GetValue(colonistGroups);
            int ungroupedAt = (int)ungroupedAtField.GetValue(colonistGroups);

            var sb = new StringBuilder(256);
            sb.Append(HeaderPrefix).Append(nextId).Append('|').Append(ungroupedAt);

            if (groupsField.GetValue(colonistGroups) is IList groups)
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    object g = groups[i];
                    if (g == null)
                        continue;

                    int id = (int)groupIdField.GetValue(g);
                    string name = EncodeString(groupNameField.GetValue(g) as string);
                    string icon = EncodeString(groupIconField.GetValue(g) as string);
                    int color = Convert.ToInt32(groupColorField.GetValue(g));
                    string customColor = EncodeString(groupCustomColorField.GetValue(g) as string);
                    string folded = (bool)groupFoldedField.GetValue(g) ? "1" : "0";
                    string hidden = (bool)groupHiddenField.GetValue(g) ? "1" : "0";
                    string ownFrame = (bool)groupOwnFrameField.GetValue(g) ? "1" : "0";
                    string nameIcon = (bool)groupNameIconField.GetValue(g) ? "1" : "0";

                    sb.Append("\nG|")
                      .Append(id).Append('|')
                      .Append(name).Append('|')
                      .Append(icon).Append('|')
                      .Append(color).Append('|')
                      .Append(customColor).Append('|')
                      .Append(folded).Append('|')
                      .Append(hidden).Append('|')
                      .Append(ownFrame).Append('|')
                      .Append(nameIcon).Append('|');

                    if (groupMembersField.GetValue(g) is IList members)
                    {
                        AppendPawnIds(sb, members);
                    }
                }
            }

            if (hiddenPawnsField.GetValue(colonistGroups) is IList hiddenPawns && hiddenPawns.Count > 0)
            {
                int startLen = sb.Length;
                sb.Append("\nH|");
                int beforeIds = sb.Length;
                AppendPawnIds(sb, hiddenPawns);
                if (sb.Length == beforeIds)
                {
                    sb.Length = startLen;
                }
            }

            if (foldedFramesField.GetValue(colonistGroups) is IList foldedFrames && foldedFrames.Count > 0)
            {
                bool any = false;
                int startLen = sb.Length;
                sb.Append("\nF|");
                for (int i = 0; i < foldedFrames.Count; i++)
                {
                    if (!(foldedFrames[i] is string frameId) || string.IsNullOrEmpty(frameId))
                        continue;

                    if (any)
                        sb.Append(',');
                    sb.Append(EncodeString(frameId));
                    any = true;
                }
                if (!any)
                {
                    sb.Length = startLen;
                }
            }

            if (titleColorsField.GetValue(colonistGroups) is IList titleColors)
            {
                for (int i = 0; i < titleColors.Count; i++)
                {
                    object entry = titleColors[i];
                    if (entry == null)
                        continue;

                    if (!(titlePawnField.GetValue(entry) is Pawn pawn) || pawn.Discarded)
                        continue;

                    string hex = titleColorValueField.GetValue(entry) as string;
                    if (string.IsNullOrEmpty(hex))
                        continue;

                    sb.Append("\nT|").Append(pawn.thingIDNumber).Append('|').Append(EncodeString(hex));
                }
            }

            return sb.ToString();
        }

        public static bool Apply(object colonistGroups, string payload, out int unresolvedPawns)
        {
            unresolvedPawns = 0;
            if (!IsReady || colonistGroups == null || string.IsNullOrEmpty(payload)
                || !payload.StartsWith(HeaderPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            string[] lines = payload.Split('\n');
            if (lines.Length == 0)
                return false;

            string[] header = lines[0].Split('|');
            if (header.Length < 3 || !int.TryParse(header[1], out int parsedNextId) || !int.TryParse(header[2], out int ungroupedAt))
                return false;

            Dictionary<int, Pawn> pawnsById = BuildPawnLookup();
            var parsedGroups = new List<object>();
            var parsedHidden = new List<Pawn>();
            var parsedFolded = new List<string>();
            var parsedTitles = new List<object>();
            int maxGroupId = 0;

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line))
                    continue;

                string[] parts = line.Split('|');
                if (parts.Length < 2)
                    continue;

                switch (parts[0])
                {
                    case "G":
                        if (parts.Length < 11 || !int.TryParse(parts[1], out int id) || !int.TryParse(parts[4], out int colorInt))
                            continue;

                        object group = Activator.CreateInstance(colonistGroupType);
                        groupIdField.SetValue(group, id);
                        groupNameField.SetValue(group, DecodeString(parts[2]));
                        string icon = DecodeString(parts[3]);
                        groupIconField.SetValue(group, string.IsNullOrEmpty(icon) ? "users-three" : icon);
                        groupColorField.SetValue(group, Enum.ToObject(groupColorField.FieldType, colorInt));
                        string customColor = DecodeString(parts[5]);
                        groupCustomColorField.SetValue(group, string.IsNullOrEmpty(customColor) ? null : customColor);
                        groupFoldedField.SetValue(group, parts[6] == "1");
                        groupHiddenField.SetValue(group, parts[7] == "1");
                        groupOwnFrameField.SetValue(group, parts[8] == "1");
                        groupNameIconField.SetValue(group, parts[9] == "1");

                        if (groupMembersField.GetValue(group) is IList memberList)
                        {
                            memberList.Clear();
                            AddResolvedPawns(parts[10], pawnsById, memberList, ref unresolvedPawns);
                        }

                        if (id > maxGroupId)
                            maxGroupId = id;
                        parsedGroups.Add(group);
                        break;

                    case "H":
                        AddResolvedPawns(parts[1], pawnsById, parsedHidden, ref unresolvedPawns);
                        break;

                    case "F":
                        if (!string.IsNullOrEmpty(parts[1]))
                        {
                            string[] encodedFrames = parts[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                            for (int f = 0; f < encodedFrames.Length; f++)
                            {
                                string frameId = DecodeString(encodedFrames[f]);
                                if (!string.IsNullOrEmpty(frameId))
                                    parsedFolded.Add(frameId);
                            }
                        }
                        break;

                    case "T":
                        if (parts.Length >= 3 && int.TryParse(parts[1], out int pawnId))
                        {
                            if (pawnsById.TryGetValue(pawnId, out Pawn pawn))
                            {
                                string hex = DecodeString(parts[2]);
                                if (!string.IsNullOrEmpty(hex))
                                {
                                    object entry = Activator.CreateInstance(titleColorType);
                                    titlePawnField.SetValue(entry, pawn);
                                    titleColorValueField.SetValue(entry, hex);
                                    parsedTitles.Add(entry);
                                }
                            }
                            else
                            {
                                unresolvedPawns++;
                            }
                        }
                        break;
                }
            }

            if (groupsField.GetValue(colonistGroups) is IList targetGroups)
            {
                targetGroups.Clear();
                for (int i = 0; i < parsedGroups.Count; i++)
                    targetGroups.Add(parsedGroups[i]);
            }

            if (hiddenPawnsField.GetValue(colonistGroups) is IList targetHidden)
            {
                targetHidden.Clear();
                for (int i = 0; i < parsedHidden.Count; i++)
                    targetHidden.Add(parsedHidden[i]);
            }

            if (foldedFramesField.GetValue(colonistGroups) is IList targetFolded)
            {
                targetFolded.Clear();
                for (int i = 0; i < parsedFolded.Count; i++)
                    targetFolded.Add(parsedFolded[i]);
            }

            if (titleColorsField.GetValue(colonistGroups) is IList targetTitles)
            {
                targetTitles.Clear();
                for (int i = 0; i < parsedTitles.Count; i++)
                    targetTitles.Add(parsedTitles[i]);
            }

            ungroupedAtField.SetValue(colonistGroups, ungroupedAt);
            nextIdField.SetValue(colonistGroups, Math.Max(parsedNextId, maxGroupId + 1));
            titleColorOfField?.SetValue(colonistGroups, null);

            NotifyChanged();
            return true;
        }

        private static void AppendPawnIds(StringBuilder sb, IList pawns)
        {
            bool any = false;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (!(pawns[i] is Pawn pawn) || pawn.Discarded)
                    continue;

                if (any)
                    sb.Append(',');
                sb.Append(pawn.thingIDNumber);
                any = true;
            }
        }

        private static void AddResolvedPawns(string csv, Dictionary<int, Pawn> pawnsById, IList target, ref int unresolved)
        {
            if (string.IsNullOrEmpty(csv))
                return;

            string[] tokens = csv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!int.TryParse(tokens[i], out int pawnId))
                    continue;

                if (pawnsById.TryGetValue(pawnId, out Pawn pawn))
                {
                    target.Add(pawn);
                }
                else
                {
                    unresolved++;
                }
            }
        }

        private static Dictionary<int, Pawn> BuildPawnLookup()
        {
            var map = new Dictionary<int, Pawn>();

            if (Find.Maps != null)
            {
                for (int m = 0; m < Find.Maps.Count; m++)
                {
                    IReadOnlyList<Pawn> pawns = Find.Maps[m]?.mapPawns?.AllPawns;
                    if (pawns == null)
                        continue;

                    for (int p = 0; p < pawns.Count; p++)
                    {
                        Pawn pawn = pawns[p];
                        if (pawn != null && !pawn.Discarded)
                            map[pawn.thingIDNumber] = pawn;
                    }
                }
            }

            if (Find.WorldObjects?.Caravans != null)
            {
                List<Caravan> caravans = Find.WorldObjects.Caravans;
                for (int c = 0; c < caravans.Count; c++)
                {
                    List<Pawn> pawns = caravans[c]?.PawnsListForReading;
                    if (pawns == null)
                        continue;

                    for (int p = 0; p < pawns.Count; p++)
                    {
                        Pawn pawn = pawns[p];
                        if (pawn != null && !pawn.Discarded)
                            map[pawn.thingIDNumber] = pawn;
                    }
                }
            }

            if (Find.WorldPawns?.AllPawnsAliveOrDead != null)
            {
                List<Pawn> pawns = Find.WorldPawns.AllPawnsAliveOrDead;
                for (int p = 0; p < pawns.Count; p++)
                {
                    Pawn pawn = pawns[p];
                    if (pawn != null && !pawn.Discarded)
                        map[pawn.thingIDNumber] = pawn;
                }
            }

            return map;
        }

        private static string EncodeString(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        private static string DecodeString(string encoded)
        {
            if (string.IsNullOrEmpty(encoded))
                return string.Empty;

            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
