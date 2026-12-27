using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MPCompat_LfsQuests
{
    internal static class QuestBridge
    {
        private static Func<bool> colonyFactionsActiveGetter;
        private static Func<bool> ownOnlyGetter;
        private static Action<bool> ownOnlySetter;
        private static Func<Quest, bool> visibleMethod;
        private static Func<Quest, bool> canManageMethod;
        private static Func<Quest, string> affiliationMethod;
        private static Func<Quest, int, bool> mayDismissMethod;
        private static Func<int> actingColonyGetter;

        public static bool HasBridge { get; private set; }
        public static MethodInfo OwnOnlySetterInfo { get; private set; }
        public static MethodInfo OverviewFilterPostfixInfo { get; private set; }
        public static MethodInfo QuestSelectionRefreshInfo { get; private set; }

        public static void Init()
        {
            Type colonyFactionsType = AccessTools.TypeByName("ColonyTogether.ColonyFactions");
            Type overviewType = AccessTools.TypeByName("ColonyTogether.ColonyQuestOverview");
            Type sharedQuestsType = AccessTools.TypeByName("ColonyTogether.SharedQuests");
            Type progressionType = AccessTools.TypeByName("ColonyTogether.ColonyProgression");
            Type overviewFilterType = AccessTools.TypeByName("ColonyTogether.ColonyQuestOverviewFilter");

            MethodInfo activeGet = colonyFactionsType != null
                ? AccessTools.PropertyGetter(colonyFactionsType, "Active")
                : null;
            MethodInfo ownOnlyGet = overviewType != null
                ? AccessTools.PropertyGetter(overviewType, "OwnOnly")
                : null;
            MethodInfo ownOnlySet = overviewType != null
                ? AccessTools.PropertySetter(overviewType, "OwnOnly")
                : null;
            MethodInfo visible = overviewType != null
                ? AccessTools.Method(overviewType, "Visible", new[] { typeof(Quest) })
                : null;

            if (activeGet == null || ownOnlyGet == null || ownOnlySet == null || visible == null)
            {
                HasBridge = false;
                return;
            }

            colonyFactionsActiveGetter = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), activeGet);
            ownOnlyGetter = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), ownOnlyGet);
            ownOnlySetter = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), ownOnlySet);
            visibleMethod = (Func<Quest, bool>)Delegate.CreateDelegate(typeof(Func<Quest, bool>), visible);
            OwnOnlySetterInfo = ownOnlySet;

            MethodInfo canManage = AccessTools.Method(overviewType, "CanManage", new[] { typeof(Quest) });
            if (canManage != null && canManage.IsStatic && canManage.ReturnType == typeof(bool))
            {
                canManageMethod = (Func<Quest, bool>)Delegate.CreateDelegate(typeof(Func<Quest, bool>), canManage);
            }

            MethodInfo affiliation = AccessTools.Method(overviewType, "Affiliation", new[] { typeof(Quest) });
            if (affiliation != null && affiliation.IsStatic && affiliation.ReturnType == typeof(string))
            {
                affiliationMethod = (Func<Quest, string>)Delegate.CreateDelegate(typeof(Func<Quest, string>), affiliation);
            }

            if (sharedQuestsType != null)
            {
                MethodInfo mayDismiss = AccessTools.Method(sharedQuestsType, "MayDismiss", new[] { typeof(Quest), typeof(int) });
                if (mayDismiss != null && mayDismiss.IsStatic && mayDismiss.ReturnType == typeof(bool))
                {
                    mayDismissMethod = (Func<Quest, int, bool>)Delegate.CreateDelegate(typeof(Func<Quest, int, bool>), mayDismiss);
                }
            }

            if (progressionType != null)
            {
                MethodInfo actingGet = AccessTools.PropertyGetter(progressionType, "ActingColony");
                if (actingGet != null && actingGet.IsStatic && actingGet.ReturnType == typeof(int))
                {
                    actingColonyGetter = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), actingGet);
                }
            }

            if (overviewFilterType != null)
            {
                OverviewFilterPostfixInfo = AccessTools.Method(overviewFilterType, "Postfix", new[] { typeof(Rect) });
            }

            Type questSelectionType = AccessTools.TypeByName("ColonyTogether.GenericQuestSelection");
            if (questSelectionType != null)
            {
                QuestSelectionRefreshInfo = AccessTools.Method(
                    questSelectionType,
                    "Refresh",
                    new[] { typeof(IReadOnlyList<Quest>) });
            }

            HasBridge = true;
        }

        public static bool IsColonyFactionsActive
        {
            get
            {
                if (!HasBridge)
                    return false;

                try
                {
                    return colonyFactionsActiveGetter();
                }
                catch (Exception ex)
                {
                    Log.ErrorOnce("[MPCompat_LfsQuests] Error reading ColonyFactions.Active: " + ex.Message, 0x4C465101);
                    return false;
                }
            }
        }

        public static bool OwnOnly
        {
            get
            {
                if (!HasBridge)
                    return false;

                try
                {
                    return ownOnlyGetter();
                }
                catch (Exception ex)
                {
                    Log.ErrorOnce("[MPCompat_LfsQuests] Error reading ColonyQuestOverview.OwnOnly: " + ex.Message, 0x4C465102);
                    return false;
                }
            }
            set
            {
                if (!HasBridge)
                    return;

                try
                {
                    ownOnlySetter(value);
                }
                catch (Exception ex)
                {
                    Log.ErrorOnce("[MPCompat_LfsQuests] Error setting ColonyQuestOverview.OwnOnly: " + ex.Message, 0x4C465103);
                }
            }
        }

        public static bool IsQuestVisible(Quest quest)
        {
            if (!HasBridge || quest == null)
                return true;

            try
            {
                return visibleMethod(quest);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[MPCompat_LfsQuests] Error evaluating ColonyQuestOverview.Visible: " + ex.Message, 0x4C465104);
                return true;
            }
        }

        public static string GetAffiliation(Quest quest)
        {
            if (!HasBridge || affiliationMethod == null || quest == null)
                return "";

            try
            {
                return affiliationMethod(quest) ?? "";
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[MPCompat_LfsQuests] Error reading ColonyQuestOverview.Affiliation: " + ex.Message, 0x4C465105);
                return "";
            }
        }

        public static bool CanDismiss(Quest quest)
        {
            if (!HasBridge || quest == null)
                return false;

            try
            {
                // UI visibility may fall back to unfiltered. A destructive action needs a positive decision.
                if (!colonyFactionsActiveGetter())
                    return true;

                return canManageMethod != null && mayDismissMethod != null && actingColonyGetter != null
                    && canManageMethod(quest) && mayDismissMethod(quest, actingColonyGetter());
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[MPCompat_LfsQuests] Error checking quest dismiss permission: " + ex.Message, 0x4C465106);
                return false;
            }
        }
    }
}
