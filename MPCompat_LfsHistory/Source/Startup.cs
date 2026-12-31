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

        private struct CombatScopeState
        {
            public IDisposable Scope;
            public Faction Owner;
        }

        private static readonly MethodInfo TargetFreeColonistsGetter = AccessTools.PropertyGetter(
            typeof(PawnsFinder),
            nameof(PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists));

        private static readonly MethodInfo OwnFreeColonistsMethod = AccessTools.Method(
            typeof(Startup),
            nameof(OwnFreeColonists));

        private static readonly List<Pawn> ownFreeColonistsBuffer = new List<Pawn>();

        private static readonly Dictionary<int, int> inferredThreatOwners = new Dictionary<int, int>();
        private static Game inferredForGame;

        private static FieldInfo threatIdField;
        private static FieldInfo threatMapIdField;
        private static FieldInfo threatSettledField;
        private static FieldInfo threatCreditsField;
        private static FieldInfo threatLossesField;
        private static FieldInfo threatWoundsField;
        private static FieldInfo creditIdField;
        private static FieldInfo lossIdField;
        private static FieldInfo woundIdField;

        private static FieldInfo combatRecordThreatsField;
        private static MethodInfo combatRecordThreatOfMethod;
        private static MethodInfo combatRecordShownMethod;
        private static FieldInfo combatPageBuiltForField;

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
            Type historyTabType = AccessTools.TypeByName("UIRethemed.History.HistoryTab");
            Type combatRecordType = AccessTools.TypeByName("UIRethemed.History.CombatRecord");
            Type combatPageType = AccessTools.TypeByName("UIRethemed.History.CombatPage");
            Type threatType = AccessTools.TypeByName("UIRethemed.History.Threat");
            Type workRecordType = AccessTools.TypeByName("UIRethemed.History.WorkRecord");
            Type workPageType = AccessTools.TypeByName("UIRethemed.History.WorkPage");

            if (statisticsPageType == null && archivePageType == null && graphPageType == null
                && combatRecordType == null && workRecordType == null && workPageType == null)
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

            installed += GraphViews.Install(harmony, graphPageType);
            installed += PatchOwnFreeColonists(harmony, workPageType, workRecordType, historyTabType, statisticsPageType);
            installed += PatchCombat(harmony, combatRecordType, combatPageType, threatType);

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

        private static int PatchOwnFreeColonists(
            Harmony harmony,
            Type workPageType,
            Type workRecordType,
            Type historyTabType,
            Type statisticsPageType)
        {
            if (TargetFreeColonistsGetter == null || OwnFreeColonistsMethod == null)
                return 0;

            var transpiler = new HarmonyMethod(typeof(Startup), nameof(OwnFreeColonists_Transpiler));
            int count = 0;

            MethodInfo workPageBuild = workPageType != null && workRecordType != null
                ? AccessTools.Method(workPageType, "Build", new[] { workRecordType })
                : null;
            if (workPageBuild != null)
            {
                harmony.Patch(workPageBuild, transpiler: transpiler);
                count++;
            }

            MethodInfo workRecordSample = workRecordType != null
                ? AccessTools.Method(workRecordType, "Sample", Type.EmptyTypes)
                : null;
            if (workRecordSample != null)
            {
                harmony.Patch(workRecordSample, transpiler: transpiler);
                count++;
            }

            MethodInfo gatherSummary = historyTabType != null
                ? AccessTools.Method(historyTabType, "GatherSummary", new[] { typeof(Map) })
                : null;
            if (gatherSummary != null)
            {
                harmony.Patch(gatherSummary, transpiler: transpiler);
                count++;
            }

            MethodInfo statsBuild = statisticsPageType != null
                ? AccessTools.Method(statisticsPageType, "Build", Type.EmptyTypes)
                : null;
            if (statsBuild != null)
            {
                harmony.Patch(statsBuild, transpiler: transpiler);
                count++;
            }

            MethodInfo statsCards = statisticsPageType != null
                ? AccessTools.Method(statisticsPageType, "Cards", new[] { typeof(Rect) })
                : null;
            if (statsCards != null)
            {
                harmony.Patch(statsCards, transpiler: transpiler);
                count++;
            }

            return count;
        }

        private static int PatchCombat(Harmony harmony, Type combatRecordType, Type combatPageType, Type threatType)
        {
            if (combatRecordType == null || threatType == null)
                return 0;

            int count = 0;

            threatIdField = AccessTools.Field(threatType, "id");
            threatMapIdField = AccessTools.Field(threatType, "mapId");
            threatSettledField = AccessTools.Field(threatType, "settled");
            threatCreditsField = AccessTools.Field(threatType, "credits");
            threatLossesField = AccessTools.Field(threatType, "losses");
            threatWoundsField = AccessTools.Field(threatType, "wounds");

            Type creditType = AccessTools.TypeByName("UIRethemed.History.Credit");
            Type lossType = AccessTools.TypeByName("UIRethemed.History.Loss");
            Type woundType = AccessTools.TypeByName("UIRethemed.History.Wound");
            creditIdField = creditType != null ? AccessTools.Field(creditType, "id") : null;
            lossIdField = lossType != null ? AccessTools.Field(lossType, "id") : null;
            woundIdField = woundType != null ? AccessTools.Field(woundType, "id") : null;

            combatRecordThreatsField = AccessTools.Field(combatRecordType, "threats");
            combatRecordThreatOfMethod = AccessTools.Method(combatRecordType, "ThreatOf", new[] { typeof(Pawn) });
            combatRecordShownMethod = AccessTools.Method(combatRecordType, "Shown", new[] { threatType });
            combatPageBuiltForField = combatPageType != null ? AccessTools.Field(combatPageType, "builtFor") : null;

            if (combatRecordShownMethod != null && threatMapIdField != null)
            {
                harmony.Patch(combatRecordShownMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(CombatShown_Postfix)));
                count++;
            }

            MethodInfo refreshMethod = AccessTools.Method(combatRecordType, "Refresh", Type.EmptyTypes);
            if (refreshMethod != null)
            {
                harmony.Patch(refreshMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(CombatRefresh_Postfix)));
                count++;
            }

            var graphPrefix = new HarmonyMethod(typeof(Startup), nameof(CombatGraphWorkerEvents_Prefix));
            string[] workerTypeNames =
            {
                "UIRethemed.History.CombatGraphWorker_EnemiesKilled",
                "UIRethemed.History.CombatGraphWorker_ColonistsKilled"
            };
            foreach (string workerName in workerTypeNames)
            {
                Type workerType = AccessTools.TypeByName(workerName);
                MethodInfo eventsMethod = workerType != null
                    ? AccessTools.Method(workerType, "Events", new[] { threatType, typeof(List<int>) })
                    : null;
                if (eventsMethod != null && combatRecordShownMethod != null)
                {
                    harmony.Patch(eventsMethod, prefix: graphPrefix);
                    count++;
                }
            }

            MethodInfo snapshotMethod = AccessTools.Method(combatRecordType, "Snapshot", new[] { typeof(Map) });
            if (snapshotMethod != null)
            {
                harmony.Patch(
                    snapshotMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(CombatSnapshot_Prefix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(CombatScope_Finalizer)));
                count++;
            }

            MethodInfo beginMethod = AccessTools.GetDeclaredMethods(combatRecordType)
                .FirstOrDefault(m => m.Name == "Begin" && m.GetParameters().Length == 4);
            if (beginMethod != null)
            {
                harmony.Patch(
                    beginMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(CombatBegin_Prefix)),
                    postfix: new HarmonyMethod(typeof(Startup), nameof(CombatBegin_Postfix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(CombatBegin_Finalizer)));
                count++;
            }

            MethodInfo followMethod = AccessTools.Method(combatRecordType, "Follow", new[] { threatType });
            if (followMethod != null)
            {
                harmony.Patch(
                    followMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(CombatFollow_Prefix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(CombatScope_Finalizer)));
                count++;
            }

            MethodInfo damagedMethod = AccessTools.Method(combatRecordType, "Damaged", new[] { typeof(Pawn), typeof(Pawn), typeof(float) });
            if (damagedMethod != null)
            {
                harmony.Patch(
                    damagedMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(CombatPawnPair_Prefix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(CombatScope_Finalizer)));
                count++;
            }

            MethodInfo struckMethod = AccessTools.Method(combatRecordType, "Struck", new[] { typeof(Pawn), typeof(Pawn), typeof(bool) });
            if (struckMethod != null)
            {
                harmony.Patch(
                    struckMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(CombatPawnPair_Prefix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(CombatScope_Finalizer)));
                count++;
            }

            MethodInfo kidnappedMethod = AccessTools.Method(combatRecordType, "Kidnapped", new[] { typeof(Pawn), typeof(Pawn) });
            if (kidnappedMethod != null)
            {
                harmony.Patch(
                    kidnappedMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(CombatPawnPair_Prefix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(CombatScope_Finalizer)));
                count++;
            }

            return count;
        }

        internal static void OnColonyDataLoaded()
        {
            inferredThreatOwners.Clear();
            inferredForGame = Current.Game;
            combatPageBuiltForField?.SetValue(null, null);
        }

        private static List<Pawn> OwnFreeColonists()
        {
            List<Pawn> all = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists;
            if (!Multiplayer.InSession)
                return all;

            Faction own = Faction.OfPlayerSilentFail;
            if (own == null)
                return all;

            ownFreeColonistsBuffer.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                Pawn pawn = all[i];
                if (pawn != null && pawn.Faction == own)
                {
                    ownFreeColonistsBuffer.Add(pawn);
                }
            }
            return ownFreeColonistsBuffer;
        }

        private static IEnumerable<CodeInstruction> OwnFreeColonists_Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            int replaced = 0;
            var list = new List<CodeInstruction>(instructions);

            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && Equals(ins.operand, TargetFreeColonistsGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = OwnFreeColonistsMethod;
                    replaced++;
                }
            }

            if (replaced == 0)
            {
                Log.Warning($"[MPCompat_LfsHistory] Transpiler found no FreeColonists getter calls in {original?.DeclaringType?.FullName}.{original?.Name}.");
            }

            return list;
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

        private static bool CombatGraphWorkerEvents_Prefix(object threat)
        {
            if (!Multiplayer.InSession || threat == null || combatRecordShownMethod == null)
                return true;

            object result = combatRecordShownMethod.Invoke(null, new[] { threat });
            return !(result is bool shown) || shown;
        }

        private static void CombatShown_Postfix(object threat, ref bool __result)
        {
            if (!__result || !Multiplayer.InSession || threat == null)
                return;

            Faction own = Faction.OfPlayerSilentFail;
            if (own == null)
                return;

            int threatId = threatIdField != null ? (int)threatIdField.GetValue(threat) : -1;
            if (threatId > 0 && LfsHistoryColonyData.TryGetThreatOwner(threatId, out int ownerId))
            {
                if (ownerId >= 0 && ownerId != own.loadID)
                {
                    __result = false;
                }
                return;
            }

            int mapId = threatMapIdField != null ? (int)threatMapIdField.GetValue(threat) : -1;
            if (LfsHistoryColonyData.TryGetMapOwner(mapId, out ownerId))
            {
                if (ownerId >= 0 && ownerId != own.loadID)
                {
                    __result = false;
                }
                return;
            }

            if (TryInferThreatOwner(threat, threatId, own, out ownerId) && ownerId >= 0 && ownerId != own.loadID)
            {
                __result = false;
            }
        }

        private static bool TryInferThreatOwner(object threat, int threatId, Faction own, out int ownerId)
        {
            ownerId = -1;
            if (inferredForGame != Current.Game)
            {
                inferredThreatOwners.Clear();
                inferredForGame = Current.Game;
            }

            bool settled = threatSettledField != null && (bool)threatSettledField.GetValue(threat);
            if (settled && threatId > 0 && inferredThreatOwners.TryGetValue(threatId, out int cachedOwner))
            {
                // A failed dictionary lookup must not overwrite the unknown (-1) sentinel with zero.
                ownerId = cachedOwner;
                return ownerId >= 0;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            CollectEntryIds(threatCreditsField, creditIdField, threat, ids);
            CollectEntryIds(threatLossesField, lossIdField, threat, ids);
            CollectEntryIds(threatWoundsField, woundIdField, threat, ids);

            if (ids.Count == 0)
            {
                if (settled && threatId > 0)
                    inferredThreatOwners[threatId] = -1;
                return false;
            }

            int otherPlayerOwner = -1;
            bool foundOwn = false;

            if (Find.Maps != null)
            {
                for (int m = 0; m < Find.Maps.Count && !foundOwn; m++)
                {
                    Map map = Find.Maps[m];
                    if (map?.mapPawns?.AllPawns == null)
                        continue;

                    ScanPawnsForOwner(map.mapPawns.AllPawns, ids, own, ref foundOwn, ref otherPlayerOwner);
                }
            }

            if (!foundOwn && Find.WorldPawns != null)
            {
                ScanPawnsForOwner(Find.WorldPawns.AllPawnsAliveOrDead, ids, own, ref foundOwn, ref otherPlayerOwner);
            }

            if (foundOwn)
            {
                ownerId = own.loadID;
            }
            else if (otherPlayerOwner >= 0)
            {
                ownerId = otherPlayerOwner;
            }

            if (settled && threatId > 0)
            {
                inferredThreatOwners[threatId] = ownerId;
            }

            return ownerId >= 0;
        }

        private static void CollectEntryIds(FieldInfo listField, FieldInfo idField, object threat, HashSet<string> ids)
        {
            if (listField == null || idField == null)
                return;

            var list = listField.GetValue(threat) as IList;
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                object entry = list[i];
                if (entry == null)
                    continue;

                if (idField.GetValue(entry) is string id && !string.IsNullOrEmpty(id))
                {
                    ids.Add(id);
                }
            }
        }

        private static void ScanPawnsForOwner(
            IReadOnlyList<Pawn> pawns,
            HashSet<string> ids,
            Faction own,
            ref bool foundOwn,
            ref int otherPlayerOwner)
        {
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || !ids.Contains(pawn.ThingID))
                    continue;

                Faction faction = pawn.Faction;
                if (faction == own)
                {
                    foundOwn = true;
                    return;
                }

                if (otherPlayerOwner < 0 && faction != null && faction.IsPlayer)
                {
                    otherPlayerOwner = faction.loadID;
                }
            }
        }

        private static void CombatRefresh_Postfix()
        {
            if (Multiplayer.InSession && Multiplayer.IsHost)
            {
                LfsHistoryColonyData.CurrentStore?.RecordCurrentMaps();
            }
        }

        private static void CombatSnapshot_Prefix(Map map, out IDisposable __state)
        {
            __state = EnterHostScope(ResolveMapColony(map, null));
        }

        private static void CombatBegin_Prefix(IncidentParms parms, Map map, out CombatScopeState __state)
        {
            __state = default;
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return;

            Faction owner = ResolveMapColony(map, parms);
            __state.Owner = owner;
            __state.Scope = EnterHostScope(owner);
        }

        private static void CombatBegin_Postfix(object __instance, Map map, CombatScopeState __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || map == null || __instance == null)
                return;

            Faction owner = __state.Owner ?? Faction.OfPlayerSilentFail;
            if (owner == null || !owner.IsPlayer)
                return;

            LfsHistoryColonyData store = LfsHistoryColonyData.CurrentStore;
            if (store == null)
                return;

            if (map.ParentFaction != null && map.ParentFaction.IsPlayer)
            {
                store.RecordMapOwner(map.uniqueID, owner.loadID);
            }

            if (combatRecordThreatsField == null || threatIdField == null || threatMapIdField == null)
                return;

            var threats = combatRecordThreatsField.GetValue(__instance) as IList;
            if (threats == null || threats.Count == 0)
                return;

            object latest = threats[threats.Count - 1];
            if (latest == null)
                return;

            int mapId = (int)threatMapIdField.GetValue(latest);
            if (mapId == map.uniqueID)
            {
                int threatId = (int)threatIdField.GetValue(latest);
                store.RecordThreatOwner(threatId, owner.loadID);
            }
        }

        private static void CombatBegin_Finalizer(CombatScopeState __state)
        {
            __state.Scope?.Dispose();
        }

        private static void CombatFollow_Prefix(object threat, out IDisposable __state)
        {
            __state = EnterHostScope(ResolveThreatOwnerFaction(threat));
        }

        private static void CombatPawnPair_Prefix(object __instance, Pawn __0, Pawn __1, out IDisposable __state)
        {
            __state = EnterHostScope(ResolveCombatEventOwner(__instance, __0, __1));
        }

        private static void CombatScope_Finalizer(IDisposable __state)
        {
            __state?.Dispose();
        }

        private static IDisposable EnterHostScope(Faction owner)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || owner == null || !owner.IsPlayer)
                return null;

            if (owner == Faction.OfPlayerSilentFail)
                return null;

            return Multiplayer.ColonyScope(owner);
        }

        private static Faction ResolveCombatEventOwner(object combatRecord, Pawn firstPawn, Pawn secondPawn)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return null;

            if (combatRecord != null && combatRecordThreatOfMethod != null)
            {
                if (firstPawn != null)
                {
                    object threat = combatRecordThreatOfMethod.Invoke(combatRecord, new object[] { firstPawn });
                    Faction fromThreat = ResolveThreatOwnerFaction(threat);
                    if (fromThreat != null)
                        return fromThreat;
                }

                if (secondPawn != null)
                {
                    object threat = combatRecordThreatOfMethod.Invoke(combatRecord, new object[] { secondPawn });
                    Faction fromThreat = ResolveThreatOwnerFaction(threat);
                    if (fromThreat != null)
                        return fromThreat;
                }
            }

            if (firstPawn?.MapHeld != null)
            {
                Faction fromMap = ResolveMapColony(firstPawn.MapHeld, null);
                if (fromMap != null)
                    return fromMap;
            }

            if (secondPawn?.MapHeld != null)
            {
                Faction fromMap = ResolveMapColony(secondPawn.MapHeld, null);
                if (fromMap != null)
                    return fromMap;
            }

            return null;
        }

        private static Faction ResolveThreatOwnerFaction(object threat)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || threat == null)
                return null;

            int threatId = threatIdField != null ? (int)threatIdField.GetValue(threat) : -1;
            if (threatId > 0 && LfsHistoryColonyData.TryGetThreatOwner(threatId, out int ownerId))
            {
                Faction f = FindFactionById(ownerId);
                if (f != null)
                    return f;
            }

            int mapId = threatMapIdField != null ? (int)threatMapIdField.GetValue(threat) : -1;
            if (LfsHistoryColonyData.TryGetMapOwner(mapId, out ownerId))
            {
                Faction f = FindFactionById(ownerId);
                if (f != null)
                    return f;
            }

            if (mapId >= 0 && Find.Maps != null)
            {
                for (int i = 0; i < Find.Maps.Count; i++)
                {
                    Map map = Find.Maps[i];
                    if (map != null && map.uniqueID == mapId)
                        return ResolveMapColony(map, null);
                }
            }

            return null;
        }

        private static Faction ResolveMapColony(Map map, IncidentParms parms)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return null;

            if (map?.ParentFaction != null && map.ParentFaction.IsPlayer)
                return map.ParentFaction;

            if (parms != null)
            {
                Faction incidentFaction = HistoryBridge.GetIncidentFaction(parms);
                if (incidentFaction != null && incidentFaction.IsPlayer)
                    return incidentFaction;
            }

            if (map != null && LfsHistoryColonyData.TryGetMapOwner(map.uniqueID, out int mapOwnerId))
            {
                Faction fromOwner = FindFactionById(mapOwnerId);
                if (fromOwner != null)
                    return fromOwner;
            }

            if (map?.mapPawns?.AllPawnsSpawned != null)
            {
                Faction singleOwner = null;
                IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (pawn == null || pawn.RaceProps == null || !pawn.RaceProps.Humanlike)
                        continue;

                    Faction faction = pawn.Faction;
                    if (faction == null || !faction.IsPlayer)
                        continue;

                    if (singleOwner == null)
                    {
                        singleOwner = faction;
                    }
                    else if (singleOwner != faction)
                    {
                        return null;
                    }
                }
                return singleOwner;
            }

            return null;
        }

        private static Faction FindFactionById(int loadId)
        {
            if (loadId < 0 || Find.FactionManager == null)
                return null;

            List<Faction> factions = Find.FactionManager.AllFactionsListForReading;
            for (int i = 0; i < factions.Count; i++)
            {
                Faction f = factions[i];
                if (f != null && f.loadID == loadId && f.IsPlayer)
                    return f;
            }
            return null;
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
