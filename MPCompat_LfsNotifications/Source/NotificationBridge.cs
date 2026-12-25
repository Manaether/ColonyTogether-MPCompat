using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsNotifications
{
    internal static class NotificationBridge
    {
        private static bool initialized;

        private static Func<bool> getColonyFactionsActive;
        private static MethodInfo getOwnershipRules;
        private static MethodInfo colonyOfMapMethod;
        private static Func<Letter, bool> allyAlertShown;
        private static Type sharedQuestRewardLetterType;
        private static MethodInfo sharedQuestPendingFor;
        private static Func<int> getProgressionViewer;
        private static Func<Letter, int, bool> letterDismissedHidden;
        private static Func<int> getNotificationViewer;
        private static Func<Message, bool> messageShown;
        private static MethodInfo shownToMethod;
        private static MethodInfo alertVisibilityBegin;
        private static MethodInfo alertVisibilityRestore;
        private static Func<GlobalTargetInfo, bool> ownAlertTarget;
        private static Func<Quest, bool> questVisible;

        internal static bool HasInternalBridge =>
            allyAlertShown != null || messageShown != null || alertVisibilityBegin != null;

        internal static void Init()
        {
            if (initialized) return;
            initialized = true;

            try
            {
                Type colonyFactionsType = AccessTools.TypeByName("ColonyTogether.ColonyFactions");
                Type ownershipContextType = AccessTools.TypeByName("ColonyTogether.OwnershipContext");
                Type settlementDataType = null;

                if (ownershipContextType != null)
                {
                    getOwnershipRules = AccessTools.PropertyGetter(ownershipContextType, "Rules");
                    settlementDataType = getOwnershipRules?.ReturnType;
                }

                if (colonyFactionsType != null)
                {
                    MethodInfo activeGetter = AccessTools.PropertyGetter(colonyFactionsType, "Active");
                    if (activeGetter != null)
                        getColonyFactionsActive = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), activeGetter);

                    if (settlementDataType != null)
                        colonyOfMapMethod = AccessTools.Method(colonyFactionsType, "ColonyOfMap", new[] { settlementDataType, typeof(Map) });
                }

                Type allyAlertsType = AccessTools.TypeByName("ColonyTogether.AllyAlerts");
                if (allyAlertsType != null)
                {
                    MethodInfo shownMethod = AccessTools.Method(allyAlertsType, "Shown", new[] { typeof(Letter) });
                    if (shownMethod != null)
                        allyAlertShown = (Func<Letter, bool>)Delegate.CreateDelegate(typeof(Func<Letter, bool>), shownMethod);
                }

                sharedQuestRewardLetterType = AccessTools.TypeByName("ColonyTogether.SharedQuestRewardLetter");
                if (sharedQuestRewardLetterType != null)
                    sharedQuestPendingFor = AccessTools.Method(sharedQuestRewardLetterType, "PendingFor", new[] { typeof(int) });

                Type progressionNotificationsType = AccessTools.TypeByName("ColonyTogether.ProgressionNotifications");
                if (progressionNotificationsType != null)
                {
                    MethodInfo viewerGetter = AccessTools.PropertyGetter(progressionNotificationsType, "Viewer");
                    if (viewerGetter != null)
                        getProgressionViewer = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), viewerGetter);
                }

                Type letterDismissalsType = AccessTools.TypeByName("ColonyTogether.LetterDismissals");
                if (letterDismissalsType != null)
                {
                    MethodInfo hiddenMethod = AccessTools.Method(letterDismissalsType, "Hidden", new[] { typeof(Letter), typeof(int) });
                    if (hiddenMethod != null)
                        letterDismissedHidden = (Func<Letter, int, bool>)Delegate.CreateDelegate(typeof(Func<Letter, int, bool>), hiddenMethod);
                }

                Type colonyNotificationsType = AccessTools.TypeByName("ColonyTogether.ColonyNotifications");
                if (colonyNotificationsType != null)
                {
                    MethodInfo viewerGetter = AccessTools.PropertyGetter(colonyNotificationsType, "Viewer");
                    if (viewerGetter != null)
                        getNotificationViewer = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), viewerGetter);

                    MethodInfo shownMsgMethod = AccessTools.Method(colonyNotificationsType, "Shown", new[] { typeof(Message) });
                    if (shownMsgMethod != null)
                        messageShown = (Func<Message, bool>)Delegate.CreateDelegate(typeof(Func<Message, bool>), shownMsgMethod);

                    if (settlementDataType != null)
                        shownToMethod = AccessTools.Method(colonyNotificationsType, "ShownTo", new[] { settlementDataType, typeof(int), typeof(int), typeof(int) });
                }

                Type alertVisibilityType = AccessTools.TypeByName("ColonyTogether.GenericAlertVisibility");
                if (alertVisibilityType != null)
                {
                    alertVisibilityBegin = AccessTools.Method(alertVisibilityType, "Begin", new[] { typeof(AlertsReadout) });

                    MethodInfo restoreMethod = AccessTools.Method(alertVisibilityType, "Restore");
                    if (restoreMethod != null && restoreMethod.GetParameters().Length == 2)
                        alertVisibilityRestore = restoreMethod;

                    MethodInfo ownTargetMethod = AccessTools.Method(alertVisibilityType, "OwnTarget", new[] { typeof(GlobalTargetInfo) });
                    if (ownTargetMethod != null)
                        ownAlertTarget = (Func<GlobalTargetInfo, bool>)Delegate.CreateDelegate(typeof(Func<GlobalTargetInfo, bool>), ownTargetMethod);
                }

                Type colonyQuestsType = AccessTools.TypeByName("ColonyTogether.ColonyQuests");
                if (colonyQuestsType != null)
                {
                    MethodInfo visibleQuestMethod = AccessTools.Method(colonyQuestsType, "Visible", new[] { typeof(Quest) });
                    if (visibleQuestMethod != null)
                        questVisible = (Func<Quest, bool>)Delegate.CreateDelegate(typeof(Func<Quest, bool>), visibleQuestMethod);
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Optional ColonyTogether filter bridge unavailable; falling back to public API checks: {ex}", 0x4C464E01);
                getColonyFactionsActive = null;
                getOwnershipRules = null;
                colonyOfMapMethod = null;
                allyAlertShown = null;
                sharedQuestRewardLetterType = null;
                sharedQuestPendingFor = null;
                getProgressionViewer = null;
                letterDismissedHidden = null;
                getNotificationViewer = null;
                messageShown = null;
                shownToMethod = null;
                alertVisibilityBegin = null;
                alertVisibilityRestore = null;
                ownAlertTarget = null;
                questVisible = null;
            }
        }

        internal static bool IsColonyFactionsActive
        {
            get
            {
                if (!Multiplayer.InSession) return false;
                if (getColonyFactionsActive != null)
                {
                    try { return getColonyFactionsActive(); }
                    catch (Exception ex)
                    {
                        Log.ErrorOnce($"[MPCompat_LfsNotifications] Failed reading ColonyFactions.Active: {ex}", 0x4C464E02);
                    }
                }
                MpPlayer local = Multiplayer.Player(Multiplayer.LocalPlayer);
                return local != null && local.Colony > 0;
            }
        }

        internal static bool IsLetterVisible(Letter letter)
        {
            if (letter == null) return false;
            if (!Multiplayer.InSession) return true;

            try
            {
                if (allyAlertShown != null)
                {
                    if (!allyAlertShown(letter))
                        return false;

                    if (sharedQuestRewardLetterType != null && sharedQuestRewardLetterType.IsInstanceOfType(letter)
                        && sharedQuestPendingFor != null && getProgressionViewer != null)
                    {
                        if (!(bool)sharedQuestPendingFor.Invoke(letter, new object[] { getProgressionViewer() }))
                            return false;
                    }

                    if (letterDismissedHidden != null && getNotificationViewer != null
                        && letterDismissedHidden(letter, getNotificationViewer()))
                    {
                        return false;
                    }

                    return true;
                }

                // Public API fallback when internal bridge is absent
                MpPlayer local = Multiplayer.Player(Multiplayer.LocalPlayer);
                if (local != null && local.Colony > 0 && letter.lookTargets?.targets != null)
                {
                    bool sawOther = false;
                    foreach (GlobalTargetInfo target in letter.lookTargets.targets)
                    {
                        if (target.Thing == null) continue;
                        int colony = Multiplayer.ThingColony(target.Thing);
                        if (colony == local.Colony || colony == 0) return true;
                        if (colony > 0) sawOther = true;
                    }
                    if (sawOther) return false;
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Error checking letter visibility: {ex}", 0x4C464E03);
            }
            return true;
        }

        internal static bool IsMessageVisible(Message message)
        {
            if (message == null) return false;
            if (!IsColonyFactionsActive || messageShown == null) return true;
            try { return messageShown(message); }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Error checking message visibility: {ex}", 0x4C464E04);
                return true;
            }
        }

        internal static object BeginAlertVisibility(AlertsReadout readout)
        {
            if (!Multiplayer.InSession || readout == null || alertVisibilityBegin == null) return null;
            try { return alertVisibilityBegin.Invoke(null, new object[] { readout }); }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Error calling GenericAlertVisibility.Begin: {ex}", 0x4C464E05);
                return null;
            }
        }

        internal static void RestoreAlertVisibility(AlertsReadout readout, object state)
        {
            if (readout == null || state == null || alertVisibilityRestore == null) return;
            try { alertVisibilityRestore.Invoke(null, new object[] { readout, state }); }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Error calling GenericAlertVisibility.Restore: {ex}", 0x4C464E06);
            }
        }

        internal static bool IsOwnTarget(GlobalTargetInfo target)
        {
            if (!IsColonyFactionsActive) return true;
            if (ownAlertTarget != null)
            {
                try { return ownAlertTarget(target); }
                catch (Exception ex)
                {
                    Log.ErrorOnce($"[MPCompat_LfsNotifications] Error calling GenericAlertVisibility.OwnTarget: {ex}", 0x4C464E07);
                    return true;
                }
            }

            MpPlayer local = Multiplayer.Player(Multiplayer.LocalPlayer);
            if (local != null && local.Colony > 0 && target.Thing != null)
            {
                int colony = Multiplayer.ThingColony(target.Thing);
                return colony <= 0 || colony == local.Colony;
            }
            return true;
        }

        internal static bool IsQuestVisible(Quest quest)
        {
            if (quest == null) return false;
            if (!IsColonyFactionsActive || questVisible == null) return true;
            try { return questVisible(quest); }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsNotifications] Error calling ColonyQuests.Visible: {ex}", 0x4C464E08);
                return true;
            }
        }

        internal static bool IsOwnMap(Map map)
        {
            if (map == null || !IsColonyFactionsActive) return true;

            if (getOwnershipRules != null && colonyOfMapMethod != null && shownToMethod != null && getNotificationViewer != null)
            {
                try
                {
                    object rules = getOwnershipRules.Invoke(null, null);
                    if (rules == null) return true;
                    int colony = (int)colonyOfMapMethod.Invoke(null, new object[] { rules, map });
                    if (colony == 0) return true;
                    return (bool)shownToMethod.Invoke(null, new object[] { rules, getNotificationViewer(), colony, -1 });
                }
                catch (Exception ex)
                {
                    Log.ErrorOnce($"[MPCompat_LfsNotifications] Error checking map ownership visibility: {ex}", 0x4C464E09);
                    return true;
                }
            }

            MpPlayer local = Multiplayer.Player(Multiplayer.LocalPlayer);
            if (local != null && local.Colony > 0)
            {
                bool sawOther = false;
                foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
                {
                    int colony = Multiplayer.ThingColony(pawn);
                    if (colony == local.Colony || colony == 0) return true;
                    if (colony > 0) sawOther = true;
                }
                if (sawOther) return false;
            }
            return true;
        }
    }
}
