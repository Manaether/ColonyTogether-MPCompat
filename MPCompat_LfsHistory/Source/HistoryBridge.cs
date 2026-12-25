using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace MPCompat_LfsHistory
{
    internal static class HistoryBridge
    {
        private const string CtAssemblyName = "ColonyTogether.Prototype";

        private static MethodInfo statsViewMethod;
        private static FieldInfo raidsField;
        private static FieldInfo threatsField;
        private static FieldInfo killedField;
        private static FieldInfo launchedField;

        private static Func<bool> factionsActiveGetter;
        private static FieldInfo archiveViewField;
        private static FieldInfo archiveRowsField;
        private static Func<IArchivable, bool> visibleFunc;

        private static Func<List<Tale>> talesSwapFunc;
        private static Action<List<Tale>> talesRestoreAction;

        public static bool HasStatsBridge => statsViewMethod != null
            && raidsField != null && threatsField != null && killedField != null && launchedField != null;

        public static bool HasArchiveBridge => factionsActiveGetter != null
            && archiveViewField != null && archiveRowsField != null && visibleFunc != null;

        public static bool HasTalesBridge => talesSwapFunc != null && talesRestoreAction != null;

        public static bool CanFilterArchive => HasArchiveBridge && factionsActiveGetter();

        public static void Init()
        {
            Assembly ctAssembly = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (string.Equals(asm.GetName().Name, CtAssemblyName, StringComparison.Ordinal))
                    {
                        ctAssembly = asm;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (ctAssembly == null)
                return;

            InitStats(ctAssembly);
            InitArchive(ctAssembly);
            InitTales(ctAssembly);
        }

        private static void InitTales(Assembly ctAssembly)
        {
            Type talesType = ctAssembly.GetType("ColonyTogether.ColonyTales", throwOnError: false);
            if (talesType == null)
                return;

            MethodInfo swapMethod = talesType.GetMethod("Swap", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            MethodInfo restoreMethod = talesType.GetMethod("Restore", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(List<Tale>) }, null);
            if (swapMethod != null && swapMethod.ReturnType == typeof(List<Tale>) && restoreMethod != null)
            {
                talesSwapFunc = (Func<List<Tale>>)Delegate.CreateDelegate(typeof(Func<List<Tale>>), swapMethod);
                talesRestoreAction = (Action<List<Tale>>)Delegate.CreateDelegate(typeof(Action<List<Tale>>), restoreMethod);
            }
        }

        public static List<Tale> SwapTales()
        {
            return talesSwapFunc?.Invoke();
        }

        public static void RestoreTales(List<Tale> previous)
        {
            if (previous != null)
            {
                talesRestoreAction?.Invoke(previous);
            }
        }

        private static void InitStats(Assembly ctAssembly)
        {
            Type statsType = ctAssembly.GetType("ColonyTogether.ColonyHistoryStats", throwOnError: false);
            Type countsType = ctAssembly.GetType("ColonyTogether.ColonyStatCounts", throwOnError: false);
            if (statsType == null || countsType == null)
                return;

            statsViewMethod = statsType.GetMethod("View", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            raidsField = countsType.GetField("Raids", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            threatsField = countsType.GetField("Threats", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            killedField = countsType.GetField("Killed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            launchedField = countsType.GetField("Launched", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static void InitArchive(Assembly ctAssembly)
        {
            Type factionsType = ctAssembly.GetType("ColonyTogether.ColonyFactions", throwOnError: false);
            Type notificationsType = ctAssembly.GetType("ColonyTogether.ColonyNotifications", throwOnError: false);
            if (factionsType == null || notificationsType == null)
                return;

            PropertyInfo activeProp = factionsType.GetProperty("Active", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo activeGetter = activeProp?.GetGetMethod(true);
            if (activeGetter != null && activeGetter.ReturnType == typeof(bool))
            {
                factionsActiveGetter = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), activeGetter);
            }

            archiveViewField = notificationsType.GetField("ArchiveView", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            archiveRowsField = notificationsType.GetField("ArchiveRows", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

            MethodInfo visibleMethod = notificationsType.GetMethod(
                "Visible",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(IArchivable) },
                null);
            if (visibleMethod != null && visibleMethod.ReturnType == typeof(bool))
            {
                visibleFunc = (Func<IArchivable, bool>)Delegate.CreateDelegate(typeof(Func<IArchivable, bool>), visibleMethod);
            }
        }

        public static bool TryGetColonyStats(out int raids, out int threats, out int killed, out int launched)
        {
            raids = threats = killed = launched = 0;
            if (!HasStatsBridge)
                return false;

            object counts = statsViewMethod.Invoke(null, null);
            if (counts == null)
                return false;

            raids = (int)raidsField.GetValue(counts);
            threats = (int)threatsField.GetValue(counts);
            killed = (int)killedField.GetValue(counts);
            launched = (int)launchedField.GetValue(counts);
            return true;
        }

        public static bool IsArchivableVisible(IArchivable entry)
        {
            return visibleFunc == null || visibleFunc(entry);
        }

        public static List<IArchivable> GetArchiveRows()
        {
            return archiveRowsField?.GetValue(null) as List<IArchivable>;
        }

        public static void SetArchiveRows(List<IArchivable> rows)
        {
            archiveRowsField?.SetValue(null, rows);
        }

        public static int GetArchiveView()
        {
            return archiveViewField != null ? (int)archiveViewField.GetValue(null) : 0;
        }

        public static void SetArchiveView(int value)
        {
            archiveViewField?.SetValue(null, value);
        }
    }
}
