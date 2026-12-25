using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsHistory
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.history";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.History";

        private struct ArchiveScopeState
        {
            public List<IArchivable> PreviousRows;
            public bool Entered;
        }

        private static FieldInfo threatMapIdField;
        private static MethodInfo workTickMethod;

        [ThreadStatic]
        private static bool tickingWork;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type statisticsPageType = AccessTools.TypeByName("UIRethemed.History.StatisticsPage");
            Type archivePageType = AccessTools.TypeByName("UIRethemed.History.ArchivePage");
            Type graphPageType = AccessTools.TypeByName("UIRethemed.History.GraphPage");
            Type combatRecordType = AccessTools.TypeByName("UIRethemed.History.CombatRecord");
            Type threatType = AccessTools.TypeByName("UIRethemed.History.Threat");
            Type workRecordType = AccessTools.TypeByName("UIRethemed.History.WorkRecord");

            if (statisticsPageType == null && archivePageType == null && graphPageType == null
                && combatRecordType == null && workRecordType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            HistoryBridge.Init();

            var harmony = new Harmony(HarmonyId);
            int installed = 0;

            if (statisticsPageType != null && HistoryBridge.HasStatsBridge)
            {
                MethodInfo cardsMethod = AccessTools.Method(statisticsPageType, "Cards", new[] { typeof(Rect) });
                if (cardsMethod != null)
                {
                    harmony.Patch(
                        cardsMethod,
                        prefix: new HarmonyMethod(typeof(Startup), nameof(StatisticsCards_Prefix)),
                        finalizer: new HarmonyMethod(typeof(Startup), nameof(StatisticsCards_Finalizer)));
                    installed++;
                }
            }

            if (archivePageType != null && HistoryBridge.HasArchiveBridge)
            {
                MethodInfo drawMethod = AccessTools.Method(archivePageType, "Draw", new[] { typeof(Rect) });
                if (drawMethod != null)
                {
                    harmony.Patch(
                        drawMethod,
                        prefix: new HarmonyMethod(typeof(Startup), nameof(ArchiveDraw_Prefix)),
                        finalizer: new HarmonyMethod(typeof(Startup), nameof(ArchiveDraw_Finalizer)));
                    installed++;
                }
            }

            if (HistoryBridge.HasTalesBridge)
            {
                var talesPrefix = new HarmonyMethod(typeof(Startup), nameof(Tales_Prefix));
                var talesFinalizer = new HarmonyMethod(typeof(Startup), nameof(Tales_Finalizer));

                MethodInfo graphDraw = graphPageType != null
                    ? AccessTools.Method(graphPageType, "Draw", new[] { typeof(Rect) })
                    : null;
                if (graphDraw != null)
                {
                    harmony.Patch(graphDraw, prefix: talesPrefix, finalizer: talesFinalizer);
                    installed++;
                }

                MethodInfo statsBuild = statisticsPageType != null
                    ? AccessTools.Method(statisticsPageType, "Build", Type.EmptyTypes)
                    : null;
                if (statsBuild != null)
                {
                    harmony.Patch(statsBuild, prefix: talesPrefix, finalizer: talesFinalizer);
                    installed++;
                }
            }

            if (combatRecordType != null && threatType != null)
            {
                threatMapIdField = AccessTools.Field(threatType, "mapId");
                MethodInfo shownMethod = AccessTools.Method(combatRecordType, "Shown", new[] { threatType });
                if (shownMethod != null && threatMapIdField != null)
                {
                    harmony.Patch(shownMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(CombatShown_Postfix)));
                    installed++;
                }

                MethodInfo refreshMethod = AccessTools.Method(combatRecordType, "Refresh", Type.EmptyTypes);
                if (refreshMethod != null)
                {
                    harmony.Patch(refreshMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(CombatRefresh_Postfix)));
                    installed++;
                }
            }

            if (workRecordType != null)
            {
                workTickMethod = AccessTools.Method(workRecordType, "GameComponentTick", Type.EmptyTypes);
                if (workTickMethod != null)
                {
                    harmony.Patch(workTickMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(WorkTick_Prefix)));
                    installed++;
                }
            }

            Log.Message($"[MPCompat_LfsHistory] Installed {installed} per-colony history hooks.");
        }

        private static void StatisticsCards_Prefix(out int[] __state)
        {
            __state = null;
            if (!Multiplayer.InSession)
                return;

            StatsRecord statsRecord = Find.StoryWatcher?.statsRecord;
            if (statsRecord == null)
                return;

            if (!HistoryBridge.TryGetColonyStats(out int raids, out int threats, out int killed, out int launched))
                return;

            __state = new[]
            {
                statsRecord.numRaidsEnemy,
                statsRecord.numThreatBigs,
                statsRecord.colonistsKilled,
                statsRecord.colonistsLaunched
            };

            statsRecord.numRaidsEnemy = raids;
            statsRecord.numThreatBigs = threats;
            statsRecord.colonistsKilled = killed;
            statsRecord.colonistsLaunched = launched;
        }

        private static void StatisticsCards_Finalizer(int[] __state)
        {
            if (__state == null)
                return;

            StatsRecord statsRecord = Find.StoryWatcher?.statsRecord;
            if (statsRecord == null)
                return;

            statsRecord.numRaidsEnemy = __state[0];
            statsRecord.numThreatBigs = __state[1];
            statsRecord.colonistsKilled = __state[2];
            statsRecord.colonistsLaunched = __state[3];
        }

        private static void ArchiveDraw_Prefix(out ArchiveScopeState __state)
        {
            __state = default;
            if (!Multiplayer.InSession || !HistoryBridge.CanFilterArchive || Find.Archive == null)
                return;

            __state.PreviousRows = HistoryBridge.GetArchiveRows();
            List<IArchivable> filtered = Find.Archive.ArchivablesListForReading
                .Where(HistoryBridge.IsArchivableVisible)
                .ToList();

            HistoryBridge.SetArchiveRows(filtered);
            HistoryBridge.SetArchiveView(HistoryBridge.GetArchiveView() + 1);
            __state.Entered = true;
        }

        private static void ArchiveDraw_Finalizer(ArchiveScopeState __state)
        {
            if (!__state.Entered)
                return;

            HistoryBridge.SetArchiveRows(__state.PreviousRows);
            HistoryBridge.SetArchiveView(HistoryBridge.GetArchiveView() - 1);
        }

        private static void Tales_Prefix(out List<Tale> __state)
        {
            __state = Multiplayer.InSession ? HistoryBridge.SwapTales() : null;
        }

        private static void Tales_Finalizer(List<Tale> __state)
        {
            if (__state != null)
            {
                HistoryBridge.RestoreTales(__state);
            }
        }

        private static void CombatShown_Postfix(object threat, ref bool __result)
        {
            if (!__result || !Multiplayer.InSession || threat == null || threatMapIdField == null)
                return;

            Faction own = Faction.OfPlayerSilentFail;
            if (own == null)
                return;

            int mapId = (int)threatMapIdField.GetValue(threat);
            if (LfsHistoryColonyData.TryGetMapOwner(mapId, out int ownerId) && ownerId > 0 && ownerId != own.loadID)
            {
                __result = false;
            }
        }

        private static void CombatRefresh_Postfix()
        {
            if (Multiplayer.InSession && Multiplayer.IsHost)
            {
                LfsHistoryColonyData.CurrentStore?.RecordCurrentMaps();
            }
        }

        private static bool WorkTick_Prefix(object __instance)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || tickingWork || Find.FactionManager == null)
                return true;

            List<Faction> colonies = Find.FactionManager.AllFactionsListForReading
                .Where(f => f != null && f.IsPlayer)
                .ToList();

            if (colonies.Count <= 1)
                return true;

            tickingWork = true;
            try
            {
                foreach (Faction colony in colonies)
                {
                    using (Multiplayer.ColonyScope(colony))
                    {
                        workTickMethod.Invoke(__instance, null);
                    }
                }
            }
            finally
            {
                tickingWork = false;
            }

            return false;
        }
    }
}
