using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsQuests
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.quests";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Quests";
        private const string DevLabel = "DEV: Show all";
        private const string FallbackLabel = "My colony";
        private const string ToggleTooltip = "Show only quests belonging to your colony and shared quests.";

        private static readonly System.WeakReference<Game> initializedFilter = new System.WeakReference<Game>(null);
        private static MethodInfo corePanelMethod;
        private static readonly MethodInfo AddToolsWidthMethod = AccessTools.Method(
            typeof(Startup),
            nameof(AddOwnColonyToolsWidth),
            new[] { typeof(float) });

        private static Func<string, float> toggleWidthFunc;
        private static Func<Rect, string, bool, Color, string, GameFont, bool> toggleFunc;
        private static Func<Color> highlightBlueGetter;
        private static Func<bool> devToggleShownGetter;
        private static Action setDirtyAction;
        private static Func<Window, bool> themedCheck;
        private static MethodInfo selectedGetter;
        private static Action<Quest> selectQuestAction;
        private static FieldInfo questInfoQuestField;
        private static AccessTools.FieldRef<MainTabWindow_Quests, Quest> windowSelectedField;
        private static FieldInfo questsTabWindowField;
        private static FieldInfo questsTabLastSelectedField;
        private static FieldInfo questListScrollToField;
        private static FieldInfo questListPressedField;
        private static FieldInfo questFilterShownField;
        private static FieldInfo detailsPanelFlowField;
        private static FieldInfo detailsFlowColumnShowsField;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type questListType = AccessTools.TypeByName("UIRethemed.Quests.QuestList");
            if (questListType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            QuestBridge.Init();
            if (!ResolveLfsMembers(
                questListType,
                out MethodInfo drawMethod,
                out MethodInfo devToggleMethod,
                out MethodInfo pageOfMethod,
                out MethodInfo questInfoNameGetter,
                out MethodInfo dismissButtonMethod,
                out MethodInfo dismissMethod,
                out MethodInfo flipDismissedMethod,
                out MethodInfo deleteMethod))
            {
                Log.Error("[MPCompat_LfsQuests] Expected UIRethemed.Quests / Core members are missing; hooks were not installed.");
                return;
            }

            ApplyPatches(
                drawMethod,
                devToggleMethod,
                pageOfMethod,
                questInfoNameGetter,
                dismissButtonMethod,
                dismissMethod,
                flipDismissedMethod,
                deleteMethod);

            if (QuestBridge.HasBridge)
                Log.Message("[MPCompat_LfsQuests] Quests filter and ownership hooks installed.");
            else
                Log.Warning("[MPCompat_LfsQuests] Quest overview bridge unavailable. Multiplayer dismiss and delete controls are disabled.");
        }

        private static bool ResolveLfsMembers(
            Type questListType,
            out MethodInfo drawMethod,
            out MethodInfo devToggleMethod,
            out MethodInfo pageOfMethod,
            out MethodInfo questInfoNameGetter,
            out MethodInfo dismissButtonMethod,
            out MethodInfo dismissMethod,
            out MethodInfo flipDismissedMethod,
            out MethodInfo deleteMethod)
        {
            drawMethod = null;
            devToggleMethod = null;
            pageOfMethod = null;
            questInfoNameGetter = null;
            dismissButtonMethod = null;
            dismissMethod = null;
            flipDismissedMethod = null;
            deleteMethod = null;

            Type coreWidgetsType = AccessTools.TypeByName("UIRethemed.Core.CoreWidgets");
            Type themeType = AccessTools.TypeByName("UIRethemed.Core.Theme");
            Type questDataType = AccessTools.TypeByName("UIRethemed.Quests.QuestData");
            Type questsTabType = AccessTools.TypeByName("UIRethemed.Quests.QuestsTab");
            Type questInfoType = AccessTools.TypeByName("UIRethemed.Quests.QuestInfo");
            Type detailsPanelType = AccessTools.TypeByName("UIRethemed.Quests.DetailsPanel");

            if (coreWidgetsType == null || themeType == null || questDataType == null
                || questsTabType == null || questInfoType == null)
                return false;

            corePanelMethod = AccessTools.Method(
                coreWidgetsType,
                "Panel",
                new[] { typeof(Rect), typeof(string), typeof(Texture), typeof(Rect).MakeByRefType(), typeof(float) });
            MethodInfo toggleWidthMethod = AccessTools.Method(coreWidgetsType, "ToggleWidth", new[] { typeof(string) });
            MethodInfo toggleMethod = AccessTools.Method(
                coreWidgetsType,
                "Toggle",
                new[] { typeof(Rect), typeof(string), typeof(bool), typeof(Color), typeof(string), typeof(GameFont) });
            MethodInfo highlightBlueMethod = AccessTools.PropertyGetter(themeType, "HighlightBlue");

            drawMethod = AccessTools.Method(questListType, "Draw", new[] { typeof(Rect) });
            devToggleMethod = AccessTools.Method(questListType, "DevToggle", new[] { typeof(Rect), typeof(float) });
            MethodInfo devToggleShownMethod = AccessTools.PropertyGetter(questListType, "DevToggleShown");

            pageOfMethod = AccessTools.GetDeclaredMethods(questDataType)
                .FirstOrDefault(m =>
                {
                    if (m.Name != "PageOf" || !m.IsStatic)
                        return false;
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 3 && p[0].ParameterType == typeof(Quest);
                });
            MethodInfo setDirtyMethod = AccessTools.Method(questDataType, "SetDirty", Type.EmptyTypes);

            MethodInfo themedMethod = AccessTools.Method(questsTabType, "Themed", new[] { typeof(Window) });
            selectedGetter = AccessTools.PropertyGetter(questsTabType, "Selected");
            MethodInfo selectMethod = AccessTools.Method(questsTabType, "Select", new[] { typeof(Quest) });

            questInfoNameGetter = AccessTools.PropertyGetter(questInfoType, "Name");
            questInfoQuestField = AccessTools.Field(questInfoType, "quest");

            if (AccessTools.Field(typeof(MainTabWindow_Quests), "selected") != null)
            {
                windowSelectedField = AccessTools.FieldRefAccess<MainTabWindow_Quests, Quest>("selected");
            }
            questsTabWindowField = AccessTools.Field(questsTabType, "window");
            questsTabLastSelectedField = AccessTools.Field(questsTabType, "lastSelected");
            questListScrollToField = AccessTools.Field(questListType, "scrollTo");
            questListPressedField = AccessTools.Field(questListType, "pressed");

            Type questFilterType = AccessTools.TypeByName("UIRethemed.Quests.QuestFilter");
            if (questFilterType != null)
            {
                questFilterShownField = AccessTools.Field(questFilterType, "shown");
            }

            if (detailsPanelType != null)
            {
                dismissButtonMethod = AccessTools.Method(detailsPanelType, "DismissButton", new[] { typeof(Rect), typeof(Quest) });
                detailsPanelFlowField = AccessTools.Field(detailsPanelType, "flow");
            }

            Type detailsFlowType = AccessTools.TypeByName("UIRethemed.Core.DetailsFlow");
            if (detailsFlowType != null)
            {
                detailsFlowColumnShowsField = AccessTools.Field(detailsFlowType, "columnShows");
            }
            dismissMethod = AccessTools.Method(questsTabType, "Dismiss", new[] { typeof(Quest) });
            flipDismissedMethod = AccessTools.Method(questsTabType, "FlipDismissed", new[] { typeof(Quest) });
            deleteMethod = AccessTools.Method(questsTabType, "Delete", new[] { typeof(List<Quest>) });

            if (corePanelMethod == null || toggleWidthMethod == null || toggleMethod == null
                || highlightBlueMethod == null || drawMethod == null || devToggleMethod == null
                || devToggleShownMethod == null || pageOfMethod == null || setDirtyMethod == null
                || themedMethod == null || selectedGetter == null || selectMethod == null
                || questInfoNameGetter == null || questInfoQuestField == null)
                return false;

            toggleWidthFunc = (Func<string, float>)Delegate.CreateDelegate(typeof(Func<string, float>), toggleWidthMethod);
            toggleFunc = (Func<Rect, string, bool, Color, string, GameFont, bool>)Delegate.CreateDelegate(
                typeof(Func<Rect, string, bool, Color, string, GameFont, bool>), toggleMethod);
            highlightBlueGetter = (Func<Color>)Delegate.CreateDelegate(typeof(Func<Color>), highlightBlueMethod);
            devToggleShownGetter = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), devToggleShownMethod);
            setDirtyAction = (Action)Delegate.CreateDelegate(typeof(Action), setDirtyMethod);
            themedCheck = (Func<Window, bool>)Delegate.CreateDelegate(typeof(Func<Window, bool>), themedMethod);
            selectQuestAction = (Action<Quest>)Delegate.CreateDelegate(typeof(Action<Quest>), selectMethod);

            return true;
        }

        private static void ApplyPatches(
            MethodInfo drawMethod,
            MethodInfo devToggleMethod,
            MethodInfo pageOfMethod,
            MethodInfo questInfoNameGetter,
            MethodInfo dismissButtonMethod,
            MethodInfo dismissMethod,
            MethodInfo flipDismissedMethod,
            MethodInfo deleteMethod)
        {
            var harmony = new Harmony(HarmonyId);

            var guardDismiss = new HarmonyMethod(typeof(Startup), nameof(GuardDismiss_Prefix));
            if (dismissButtonMethod != null)
                harmony.Patch(dismissButtonMethod, prefix: guardDismiss);
            if (dismissMethod != null)
                harmony.Patch(dismissMethod, prefix: guardDismiss);
            if (flipDismissedMethod != null)
                harmony.Patch(flipDismissedMethod, prefix: guardDismiss);
            if (deleteMethod != null)
                harmony.Patch(deleteMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(GuardDelete_Prefix)));

            if (!QuestBridge.HasBridge)
                return;

            // QuestData gathers the pages and counts before the title-bar toggle is drawn.
            MethodInfo refresh = AccessTools.Method(pageOfMethod.DeclaringType, "Refresh", Type.EmptyTypes);
            if (refresh != null)
                harmony.Patch(refresh, prefix: new HarmonyMethod(typeof(Startup), nameof(QuestDataRefresh_Prefix)));

            harmony.Patch(drawMethod,
                transpiler: new HarmonyMethod(typeof(Startup), nameof(QuestListDraw_Transpiler)));

            harmony.Patch(devToggleMethod,
                postfix: new HarmonyMethod(typeof(Startup), nameof(DevToggle_Postfix)));

            harmony.Patch(pageOfMethod,
                postfix: new HarmonyMethod(typeof(Startup), nameof(PageOf_Postfix)));

            if (QuestBridge.OwnOnlySetterInfo != null)
            {
                harmony.Patch(QuestBridge.OwnOnlySetterInfo,
                    postfix: new HarmonyMethod(typeof(Startup), nameof(OwnOnlySetter_Postfix)));
            }

            if (QuestBridge.OverviewFilterPostfixInfo != null)
            {
                harmony.Patch(QuestBridge.OverviewFilterPostfixInfo,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(VanillaOverviewFilter_Prefix)));
            }

            if (QuestBridge.QuestSelectionRefreshInfo != null)
            {
                harmony.Patch(QuestBridge.QuestSelectionRefreshInfo,
                    postfix: new HarmonyMethod(typeof(Startup), nameof(GenericQuestSelectionRefresh_Postfix)));
            }

            if (selectedGetter != null && windowSelectedField != null && questsTabWindowField != null && questFilterShownField != null)
            {
                harmony.Patch(selectedGetter,
                    postfix: new HarmonyMethod(typeof(Startup), nameof(QuestsTabSelected_Postfix)));
            }

            harmony.Patch(questInfoNameGetter,
                postfix: new HarmonyMethod(typeof(Startup), nameof(QuestInfoName_Postfix)));
        }

        private static string GetToggleLabel()
        {
            return Translator.CanTranslate("CT.Quest.MyColony")
                ? (string)"CT.Quest.MyColony".Translate()
                : FallbackLabel;
        }

        private static bool ShowOwnColonyToggle()
        {
            return Multiplayer.InSession && QuestBridge.IsColonyFactionsActive;
        }

        private static void QuestDataRefresh_Prefix()
        {
            InitializeFilter(Current.Game);
        }

        private static void InitializeFilter(Game game)
        {
            if (game == null || (initializedFilter.TryGetTarget(out var previous) && ReferenceEquals(previous, game))
                || !ShowOwnColonyToggle())
                return;

            // ColonyQuestOverview resets OwnOnly when Current.Game changes. Allow a
            // manual toggle to persist across refreshes and reopening the same tab.
            initializedFilter.SetTarget(game);
            if (!QuestBridge.OwnOnly)
                QuestBridge.OwnOnly = true;
        }

        private static float AddOwnColonyToolsWidth(float existingWidth)
        {
            if (!ShowOwnColonyToggle())
                return existingWidth;

            return existingWidth + toggleWidthFunc(GetToggleLabel()) + 8f;
        }

        private static IEnumerable<CodeInstruction> QuestListDraw_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0;
            var list = new List<CodeInstruction>(instructions);

            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && Equals(ins.operand, corePanelMethod))
                {
                    list.Insert(i, new CodeInstruction(OpCodes.Call, AddToolsWidthMethod));
                    replaced++;
                    i++;
                }
            }

            if (replaced != 1)
            {
                Log.Warning($"[MPCompat_LfsQuests] Expected 1 CoreWidgets.Panel call in QuestList.Draw, patched {replaced}.");
            }

            return list;
        }

        private static void DevToggle_Postfix(Rect titleBar, float right)
        {
            if (!ShowOwnColonyToggle() || titleBar.width <= 0f)
                return;

            string label = GetToggleLabel();
            float width = toggleWidthFunc(label);
            float anchorRight = right - (devToggleShownGetter() ? toggleWidthFunc(DevLabel) + 6f : 0f);
            float x = anchorRight - width;
            if (x < titleBar.x)
                return;

            var rect = new Rect(x, titleBar.y + 5f, width, titleBar.height - 10f);
            bool ownOnly = QuestBridge.OwnOnly;
            if (!toggleFunc(rect, label, ownOnly, highlightBlueGetter(), ToggleTooltip, GameFont.Tiny))
                return;

            QuestBridge.OwnOnly = !ownOnly;
            setDirtyAction();
            ClearSelectionIfHidden();
        }

        private static void ClearSelectionIfHidden()
        {
            object selectedInfo = selectedGetter.Invoke(null, null);
            if (selectedInfo == null)
                return;

            var quest = questInfoQuestField.GetValue(selectedInfo) as Quest;
            if (quest != null && !QuestBridge.IsQuestVisible(quest))
            {
                selectQuestAction(null);
            }
        }

        private static void PageOf_Postfix(Quest quest, ref bool __result)
        {
            if (__result && quest != null && ShowOwnColonyToggle())
            {
                __result = QuestBridge.IsQuestVisible(quest);
            }
        }

        private static void OwnOnlySetter_Postfix()
        {
            try
            {
                setDirtyAction?.Invoke();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[MPCompat_LfsQuests] Error marking QuestData dirty: " + ex.Message, 0x4C465107);
            }
        }

        private static bool VanillaOverviewFilter_Prefix()
        {
            WindowStack stack = Find.WindowStack;
            MainTabWindow_Quests window = stack?.WindowOfType<MainTabWindow_Quests>();
            return window == null || !themedCheck(window);
        }

        private static void QuestInfoName_Postfix(object __instance, ref string __result)
        {
            if (!ShowOwnColonyToggle() || __instance == null || string.IsNullOrEmpty(__result))
                return;

            var quest = questInfoQuestField.GetValue(__instance) as Quest;
            if (quest == null)
                return;

            string affiliation = QuestBridge.GetAffiliation(quest);
            if (affiliation.Length == 0)
                return;

            string suffix = "[" + affiliation + "]";
            if (!__result.EndsWith(suffix, StringComparison.Ordinal))
            {
                __result = __result + " " + suffix;
            }
        }

        private static bool GuardDismiss_Prefix(Quest quest)
        {
            return !Multiplayer.InSession || QuestBridge.CanDismiss(quest);
        }

        private static bool GuardDelete_Prefix(ref List<Quest> quests)
        {
            if (!Multiplayer.InSession)
                return true;
            if (quests == null)
                return false;

            List<Quest> allowed = quests.Where(QuestBridge.CanDismiss).ToList();
            if (allowed.Count == 0)
                return false;

            quests = allowed;
            return true;
        }

        private static void GenericQuestSelectionRefresh_Postfix(IReadOnlyList<Quest> quests)
        {
            try
            {
                setDirtyAction?.Invoke();

                if (quests == null || quests.Count == 0)
                    return;

                RebindStaticQuestField(questsTabLastSelectedField, quests);
                RebindStaticQuestField(questListScrollToField, quests);
                RebindStaticQuestField(questListPressedField, quests);

                if (detailsPanelFlowField != null && detailsFlowColumnShowsField != null)
                {
                    object flow = detailsPanelFlowField.GetValue(null);
                    if (flow != null && detailsFlowColumnShowsField.GetValue(flow) is Quest currentFlowQuest)
                    {
                        Quest replacement = FindUniqueQuestById(quests, currentFlowQuest.id);
                        if (replacement != null && !ReferenceEquals(replacement, currentFlowQuest))
                        {
                            detailsFlowColumnShowsField.SetValue(flow, replacement);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[MPCompat_LfsQuests] Error refreshing quest selection after replica reload: " + ex.Message, 0x4C465108);
            }
        }

        private static void RebindStaticQuestField(FieldInfo field, IReadOnlyList<Quest> quests)
        {
            if (field == null)
                return;

            if (field.GetValue(null) is Quest current)
            {
                Quest replacement = FindUniqueQuestById(quests, current.id);
                if (replacement != null && !ReferenceEquals(replacement, current))
                {
                    field.SetValue(null, replacement);
                }
            }
        }

        private static Quest FindUniqueQuestById(IReadOnlyList<Quest> quests, int questId)
        {
            Quest found = null;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest q = quests[i];
                if (q != null && q.id == questId)
                {
                    if (found != null)
                        return null;
                    found = q;
                }
            }
            return found;
        }

        private static void QuestsTabSelected_Postfix(ref object __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return;

            var win = questsTabWindowField.GetValue(null) as MainTabWindow_Quests;
            if (win == null)
                return;

            Quest target = windowSelectedField(win);
            if (target == null)
                return;

            if (__result != null && ReferenceEquals(questInfoQuestField.GetValue(__result), target))
                return;

            var shown = questFilterShownField.GetValue(null) as IList;
            if (shown == null)
                return;

            int targetId = target.id;
            for (int i = 0; i < shown.Count; i++)
            {
                object item = shown[i];
                if (item != null && questInfoQuestField.GetValue(item) is Quest q && q.id == targetId)
                {
                    __result = item;
                    return;
                }
            }
        }
    }
}
