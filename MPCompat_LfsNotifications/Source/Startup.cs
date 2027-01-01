using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsNotifications
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const int MaxVisibleMessages = 12;

        private struct LettersGuiState
        {
            public List<Letter> OriginalLetters;
            public Letter[] LettersBefore;
            public Letter HoveredLetter;

            public List<Message> OriginalMessages;
            public Message[] MessagesBefore;
            public Message HoveredMessage;

            public AlertsReadout AlertsReadout;
            public object AlertState;
        }

        private static AccessTools.FieldRef<LetterStack, List<Letter>> lettersField;
        private static AccessTools.FieldRef<LetterStack, int> mouseoverLetterField;
        private static AccessTools.FieldRef<List<Message>> liveMessagesField;
        private static AccessTools.FieldRef<int> mouseoverMessageField;

        private static FieldInfo calendarFoundField;
        private static FieldInfo calendarEventTargetField;

        private static readonly MethodInfo QuestManagerListGetter = AccessTools.PropertyGetter(
            typeof(QuestManager), nameof(QuestManager.QuestsListForReading));
        private static readonly MethodInfo FilterVisibleQuestsMethod = AccessTools.Method(
            typeof(Startup), nameof(FilterVisibleQuests), new[] { typeof(QuestManager) });

        private static readonly MethodInfo FindMapsGetter = AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps));
        private static readonly MethodInfo FilterOwnMapsMethod = AccessTools.Method(
            typeof(Startup), nameof(FilterOwnMaps), Type.EmptyTypes);

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            if (AccessTools.TypeByName("UIRethemed.Notifications.LetterStackLayout") == null)
                return;

            NotificationBridge.Init();

            FieldInfo lettersInfo = AccessTools.Field(typeof(LetterStack), "letters");
            FieldInfo mouseoverLetterInfo = AccessTools.Field(typeof(LetterStack), "mouseoverLetterIndex");
            FieldInfo liveMessagesInfo = AccessTools.Field(typeof(Messages), "liveMessages");
            FieldInfo mouseoverMessageInfo = AccessTools.Field(typeof(Messages), "mouseoverMessageIndex");

            if (lettersInfo == null || mouseoverLetterInfo == null || liveMessagesInfo == null || mouseoverMessageInfo == null)
            {
                Log.Error("[MPCompat_LfsNotifications] Expected LetterStack/Messages fields are missing; hooks were not installed.");
                return;
            }

            lettersField = AccessTools.FieldRefAccess<LetterStack, List<Letter>>("letters");
            mouseoverLetterField = AccessTools.FieldRefAccess<LetterStack, int>("mouseoverLetterIndex");
            liveMessagesField = AccessTools.StaticFieldRefAccess<List<Message>>(liveMessagesInfo);
            mouseoverMessageField = AccessTools.StaticFieldRefAccess<int>(mouseoverMessageInfo);

            var harmony = new Harmony("mpcompat.lfs.notifications");

            MethodInfo lettersOnGuiMethod = AccessTools.Method(typeof(LetterStack), nameof(LetterStack.LettersOnGUI));
            if (lettersOnGuiMethod != null)
            {
                harmony.Patch(
                    lettersOnGuiMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(LettersOnGUI_Prefix)) { priority = 900 },
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(LettersOnGUI_Finalizer)) { priority = 0 });
            }

            MethodInfo alertsOnGuiMethod = AccessTools.Method(typeof(AlertsReadout), nameof(AlertsReadout.AlertsReadoutOnGUI));
            if (alertsOnGuiMethod != null)
            {
                harmony.Patch(
                    alertsOnGuiMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(AlertsOnGUI_Prefix)) { priority = 900 },
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(AlertsOnGUI_Finalizer)) { priority = 0 });
            }

            ApplyCalendarPatches(harmony);
            try
            {
                if (!QuestLetters.Install(harmony))
                    Log.Warning("[MPCompat_LfsNotifications] Host verification unavailable. Using normal letter closing rules.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_LfsNotifications] Could not install quest choice verification. " + ex);
            }

            Log.Message($"[MPCompat_LfsNotifications] Notification filter hooks installed (bridge={(NotificationBridge.HasInternalBridge ? "full" : "public-fallback")}).");
        }

        private static void ApplyCalendarPatches(Harmony harmony)
        {
            try
            {
                Type calendarDataType = AccessTools.TypeByName("UIRethemed.Notifications.CalendarData");
                Type calendarEventType = AccessTools.TypeByName("UIRethemed.Notifications.CalendarEvent");
                if (calendarDataType != null && calendarEventType != null)
                {
                    calendarFoundField = AccessTools.Field(calendarDataType, "found");
                    calendarEventTargetField = AccessTools.Field(calendarEventType, "target");
                    MethodInfo collectMethod = AccessTools.Method(calendarDataType, "Collect", Type.EmptyTypes);
                    if (collectMethod != null && calendarFoundField != null && calendarEventTargetField != null)
                    {
                        harmony.Patch(
                            collectMethod,
                            postfix: new HarmonyMethod(typeof(Startup), nameof(CalendarDataCollect_Postfix)));
                    }
                }

                Type questsSourceType = AccessTools.TypeByName("UIRethemed.Notifications.CalendarSource_Quests");
                if (questsSourceType != null && QuestManagerListGetter != null && FilterVisibleQuestsMethod != null)
                {
                    MethodInfo collectMethod = FindCollectMethod(questsSourceType);
                    if (collectMethod != null)
                        harmony.Patch(collectMethod, transpiler: new HarmonyMethod(typeof(Startup), nameof(FilterQuests_Transpiler)));
                }

                var mapsTranspiler = new HarmonyMethod(typeof(Startup), nameof(FilterMaps_Transpiler));

                Type conditionsSourceType = AccessTools.TypeByName("UIRethemed.Notifications.CalendarSource_Conditions");
                if (conditionsSourceType != null && FindMapsGetter != null && FilterOwnMapsMethod != null)
                {
                    MethodInfo collectMethod = FindCollectMethod(conditionsSourceType);
                    if (collectMethod != null)
                        harmony.Patch(collectMethod, transpiler: mapsTranspiler);
                }

                Type shipsSourceType = AccessTools.TypeByName("UIRethemed.Notifications.CalendarSource_Ships");
                if (shipsSourceType != null && FindMapsGetter != null && FilterOwnMapsMethod != null)
                {
                    MethodInfo collectMethod = FindCollectMethod(shipsSourceType);
                    if (collectMethod != null)
                        harmony.Patch(collectMethod, transpiler: mapsTranspiler);
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Failed applying optional Calendar/Due Soon patches: {ex}", 0x4C464E0A);
            }
        }

        private static MethodInfo FindCollectMethod(Type type)
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name == "Collect" && method.GetParameters().Length == 2)
                    return method;
            }
            return null;
        }

        private static void LettersOnGUI_Prefix(LetterStack __instance, out LettersGuiState __state)
        {
            __state = default;
            if (!Multiplayer.InSession) return;

            List<Letter> originalLetters = lettersField(__instance);
            if (originalLetters != null && originalLetters.Count > 0)
            {
                var filteredLetters = new List<Letter>(originalLetters.Count);
                for (int i = 0; i < originalLetters.Count; i++)
                {
                    Letter letter = originalLetters[i];
                    if (NotificationBridge.IsLetterVisible(letter))
                        filteredLetters.Add(letter);
                }

                if (filteredLetters.Count != originalLetters.Count)
                {
                    int hoverIdx = mouseoverLetterField(__instance);
                    Letter hovered = (hoverIdx >= 0 && hoverIdx < originalLetters.Count) ? originalLetters[hoverIdx] : null;
                    __state.OriginalLetters = originalLetters;
                    __state.LettersBefore = filteredLetters.ToArray();
                    __state.HoveredLetter = hovered;

                    lettersField(__instance) = filteredLetters;
                    mouseoverLetterField(__instance) = hovered == null ? -1 : filteredLetters.IndexOf(hovered);
                }
            }

            if (NotificationBridge.IsColonyFactionsActive)
            {
                List<Message> originalMessages = liveMessagesField();
                if (originalMessages != null && originalMessages.Count > 0)
                {
                    var filteredMessages = new List<Message>(Math.Min(originalMessages.Count, MaxVisibleMessages));
                    for (int i = originalMessages.Count - 1; i >= 0 && filteredMessages.Count < MaxVisibleMessages; i--)
                    {
                        Message message = originalMessages[i];
                        if (NotificationBridge.IsMessageVisible(message))
                            filteredMessages.Add(message);
                    }
                    filteredMessages.Reverse();

                    if (filteredMessages.Count != originalMessages.Count)
                    {
                        int hoverIdx = mouseoverMessageField();
                        Message hovered = (hoverIdx >= 0 && hoverIdx < originalMessages.Count) ? originalMessages[hoverIdx] : null;
                        __state.OriginalMessages = originalMessages;
                        __state.MessagesBefore = filteredMessages.ToArray();
                        __state.HoveredMessage = hovered;

                        liveMessagesField() = filteredMessages;
                        mouseoverMessageField() = hovered == null ? -1 : filteredMessages.IndexOf(hovered);
                    }
                }
            }

            AlertsReadout alerts = Find.Alerts;
            if (alerts != null)
            {
                object alertState = NotificationBridge.BeginAlertVisibility(alerts);
                if (alertState != null)
                {
                    __state.AlertsReadout = alerts;
                    __state.AlertState = alertState;
                }
            }
        }

        private static void LettersOnGUI_Finalizer(LetterStack __instance, LettersGuiState __state)
        {
            if (__state.AlertsReadout != null && __state.AlertState != null)
                NotificationBridge.RestoreAlertVisibility(__state.AlertsReadout, __state.AlertState);

            if (__state.OriginalMessages != null)
            {
                List<Message> current = liveMessagesField();
                int hoverIdx = mouseoverMessageField();
                Message hovered = (hoverIdx >= 0 && hoverIdx < current.Count) ? current[hoverIdx] : __state.HoveredMessage;

                var before = new HashSet<Message>(__state.MessagesBefore, ReferenceEqualityComparer.Instance);
                var retained = new HashSet<Message>(current, ReferenceEqualityComparer.Instance);
                __state.OriginalMessages.RemoveAll(m => before.Contains(m) && !retained.Contains(m));

                var existing = new HashSet<Message>(__state.OriginalMessages, ReferenceEqualityComparer.Instance);
                for (int i = 0; i < current.Count; i++)
                {
                    Message msg = current[i];
                    if (existing.Add(msg))
                        __state.OriginalMessages.Add(msg);
                }

                liveMessagesField() = __state.OriginalMessages;
                mouseoverMessageField() = hovered == null ? -1 : __state.OriginalMessages.IndexOf(hovered);
            }

            if (__state.OriginalLetters != null)
            {
                List<Letter> current = lettersField(__instance);
                int hoverIdx = mouseoverLetterField(__instance);
                Letter hovered = (hoverIdx >= 0 && hoverIdx < current.Count) ? current[hoverIdx] : __state.HoveredLetter;

                var before = new HashSet<Letter>(__state.LettersBefore, ReferenceEqualityComparer.Instance);
                var retained = new HashSet<Letter>(current, ReferenceEqualityComparer.Instance);
                __state.OriginalLetters.RemoveAll(l => before.Contains(l) && !retained.Contains(l));

                var existing = new HashSet<Letter>(__state.OriginalLetters, ReferenceEqualityComparer.Instance);
                for (int i = 0; i < current.Count; i++)
                {
                    Letter letter = current[i];
                    if (existing.Add(letter))
                        __state.OriginalLetters.Add(letter);
                }

                lettersField(__instance) = __state.OriginalLetters;
                mouseoverLetterField(__instance) = hovered == null ? -1 : __state.OriginalLetters.IndexOf(hovered);
            }
        }

        private static void AlertsOnGUI_Prefix(AlertsReadout __instance, out object __state)
        {
            __state = NotificationBridge.BeginAlertVisibility(__instance);
        }

        private static void AlertsOnGUI_Finalizer(AlertsReadout __instance, object __state)
        {
            if (__state != null)
                NotificationBridge.RestoreAlertVisibility(__instance, __state);
        }

        private static void CalendarDataCollect_Postfix()
        {
            if (!NotificationBridge.IsColonyFactionsActive || calendarFoundField == null || calendarEventTargetField == null)
                return;

            try
            {
                if (!(calendarFoundField.GetValue(null) is IList found))
                    return;

                for (int i = found.Count - 1; i >= 0; i--)
                {
                    object item = found[i];
                    if (item == null) continue;

                    object rawTarget = calendarEventTargetField.GetValue(item);
                    if (rawTarget is GlobalTargetInfo target && target.IsValid && !NotificationBridge.IsOwnTarget(target))
                        found.RemoveAt(i);
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Error filtering CalendarData.found: {ex}", 0x4C464E0B);
            }
        }

        private static List<Quest> FilterVisibleQuests(QuestManager manager)
        {
            List<Quest> quests = manager.QuestsListForReading;
            if (!NotificationBridge.IsColonyFactionsActive || quests == null || quests.Count == 0)
                return quests;

            var filtered = new List<Quest>(quests.Count);
            for (int i = 0; i < quests.Count; i++)
            {
                Quest quest = quests[i];
                if (NotificationBridge.IsQuestVisible(quest))
                    filtered.Add(quest);
            }
            return filtered.Count == quests.Count ? quests : filtered;
        }

        private static List<Map> FilterOwnMaps()
        {
            List<Map> maps = Find.Maps;
            if (!NotificationBridge.IsColonyFactionsActive || maps == null || maps.Count == 0)
                return maps;

            var filtered = new List<Map>(maps.Count);
            for (int i = 0; i < maps.Count; i++)
            {
                Map map = maps[i];
                if (NotificationBridge.IsOwnMap(map))
                    filtered.Add(map);
            }
            return filtered.Count == maps.Count ? maps : filtered;
        }

        private static IEnumerable<CodeInstruction> FilterQuests_Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            var list = new List<CodeInstruction>(instructions);
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if ((ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call)
                    && Equals(ins.operand, QuestManagerListGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = FilterVisibleQuestsMethod;
                    replaced++;
                }
            }

            if (replaced == 0)
                Log.Warning($"[MPCompat_LfsNotifications] Transpiler found no QuestsListForReading calls in {original?.DeclaringType?.FullName}.{original?.Name}.");

            return list;
        }

        private static IEnumerable<CodeInstruction> FilterMaps_Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            var list = new List<CodeInstruction>(instructions);
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if (ins.opcode == OpCodes.Call && Equals(ins.operand, FindMapsGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = FilterOwnMapsMethod;
                    replaced++;
                }
            }

            if (replaced == 0)
                Log.Warning($"[MPCompat_LfsNotifications] Transpiler found no Find.Maps calls in {original?.DeclaringType?.FullName}.{original?.Name}.");

            return list;
        }
    }
}
