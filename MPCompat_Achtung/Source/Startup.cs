using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MPCompat_Achtung
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.achtung";
        private const string AchtungPackageId = "brrainz.achtung";
        private const int HostWorkIntervalTicks = 15;

        private struct ContinueJobState
        {
            public IDisposable ColonyScope;
            public object ForcedWork;
            public int AllCount;
            public object JobBefore;
            public int TargetsBefore;
            public int ActiveJobIdBefore;
            public bool Tracking;
        }

        private static string forceWorkActionId;

        private static Type forcedFloatOptionType;
        private static Type forcedJobsType;
        private static Type pawnAchtungThinkerType;

        private static FieldInfo canForceField;
        private static FieldInfo actionSelectedField;
        private static FieldInfo optionsField;
        private static FieldInfo forcedPawnsField;
        private static MethodInfo canForceWorkMethod;
        private static MethodInfo applyForceWorkMethod;

        private static FieldInfo forcePawnField;
        private static FieldInfo forceCellField;
        private static FieldInfo forceWorkgiverField;

        private static MethodInfo startDraggingMethod;

        private static PropertyInfo forcedWorkInstanceProp;
        private static FieldInfo allForcedJobsField;
        private static FieldInfo hasForcedJobsField;
        private static MethodInfo hasForcedJobMethod;
        private static MethodInfo getForcedJobMethod;
        private static MethodInfo allForcedJobsMethod;
        private static MethodInfo updatePawnForcedJobsMethod;

        private static FieldInfo jobPawnField;
        private static FieldInfo jobCancelledField;
        private static FieldInfo jobTargetsField;
        private static PropertyInfo jobTargetsCountProp;
        private static FieldInfo jobActiveJobIdField;
        private static MethodInfo expandThingTargetsMethod;
        private static MethodInfo expandCellTargetsMethod;
        private static MethodInfo contractTargetsMethod;

        private static FieldInfo thinkerForcedJobsField;
        private static FieldInfo forcedJobsCountField;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 5)
                return;

            Type forcedMultiOptionType = AccessTools.TypeByName("AchtungMod.ForcedMultiFloatMenuOption");
            Type forcedWorkType = AccessTools.TypeByName("AchtungMod.ForcedWork");
            if (forcedMultiOptionType == null || forcedWorkType == null)
                return;

            forcedFloatOptionType = AccessTools.TypeByName("AchtungMod.ForcedFloatMenuOption");
            Type mouseTrackerType = AccessTools.TypeByName("AchtungMod.MouseTracker");
            Type forcedJobType = AccessTools.TypeByName("AchtungMod.ForcedJob");
            forcedJobsType = AccessTools.TypeByName("AchtungMod.ForcedJobs");
            pawnAchtungThinkerType = AccessTools.TypeByName("AchtungMod.Pawn_AchtungThinker");
            Type gameUpdatePlayPatchType = AccessTools.TypeByName("AchtungMod.Game_UpdatePlay_Patch");

            if (!ResolveMembers(forcedMultiOptionType, mouseTrackerType, forcedWorkType, forcedJobType,
                out MethodInfo activateForceActionMethod,
                out MethodInfo forcedJobStartMethod,
                out MethodInfo continueJobMethod,
                out MethodInfo removeMethod,
                out MethodInfo removeForcedJobMethod,
                out MethodInfo exposeDataMethod))
            {
                Log.Error("[MPCompat_Achtung] Expected AchtungMod members are missing; hooks were not installed.");
                return;
            }

            MethodInfo gameUpdatePlayPostfix = gameUpdatePlayPatchType != null
                ? AccessTools.Method(gameUpdatePlayPatchType, "Postfix", Type.EmptyTypes)
                : null;

            if (!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)))
            {
                Log.Error("[MPCompat_Achtung] Required RimworldMultiplayer.Api ControlRefusal support is unavailable.");
                return;
            }

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), AchtungPackageId);
            Multiplayer.RegisterLocalField(forcedWorkType, "preparing");

            forceWorkActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(ForceWorkAction),
                version: 2,
                policy: ActionPolicy.CancelNullArguments);

            if (NativeOrders.Refused(forceWorkActionId))
            {
                Log.Error("[MPCompat_Achtung] Failed to register ForceWorkAction.");
                return;
            }

            ApplyPatches(
                activateForceActionMethod,
                forcedJobStartMethod,
                continueJobMethod,
                removeMethod,
                removeForcedJobMethod,
                exposeDataMethod,
                gameUpdatePlayPostfix);

            Log.Message("[MPCompat_Achtung] Public RimworldMultiplayer.Api forced-work hooks and draft-state relay installed.");
        }

        private static bool ResolveMembers(
            Type forcedMultiOptionType,
            Type mouseTrackerType,
            Type forcedWorkType,
            Type forcedJobType,
            out MethodInfo activateForceActionMethod,
            out MethodInfo forcedJobStartMethod,
            out MethodInfo continueJobMethod,
            out MethodInfo removeMethod,
            out MethodInfo removeForcedJobMethod,
            out MethodInfo exposeDataMethod)
        {
            activateForceActionMethod = null;
            forcedJobStartMethod = null;
            continueJobMethod = null;
            removeMethod = null;
            removeForcedJobMethod = null;
            exposeDataMethod = null;

            if (forcedFloatOptionType == null || mouseTrackerType == null || forcedJobType == null
                || forcedJobsType == null || pawnAchtungThinkerType == null)
                return false;

            activateForceActionMethod = AccessTools.Method(forcedMultiOptionType, "ActivateForceAction", new[] { typeof(Rect) });
            canForceWorkMethod = AccessTools.Method(forcedMultiOptionType, "CanForceWork", new[] { typeof(Pawn), typeof(WorkGiver_Scanner), typeof(IntVec3) });
            applyForceWorkMethod = AccessTools.Method(forcedMultiOptionType, "ApplyForceWork", new[] { typeof(Pawn), typeof(WorkGiver_Scanner), typeof(IntVec3), typeof(int), typeof(int) });
            canForceField = AccessTools.Field(forcedMultiOptionType, "canForce");
            actionSelectedField = AccessTools.Field(forcedMultiOptionType, "actionSelected");
            optionsField = AccessTools.Field(forcedMultiOptionType, "options");
            forcedPawnsField = AccessTools.Field(forcedMultiOptionType, "forcedPawns");

            forcePawnField = AccessTools.Field(forcedFloatOptionType, "forcePawn");
            forceCellField = AccessTools.Field(forcedFloatOptionType, "forceCell");
            forceWorkgiverField = AccessTools.Field(forcedFloatOptionType, "forceWorkgiver");

            startDraggingMethod = AccessTools.Method(mouseTrackerType, "StartDragging", new[] { typeof(Pawn), typeof(IntVec3), typeof(Action<int>), typeof(Action) });

            forcedWorkInstanceProp = AccessTools.Property(forcedWorkType, "Instance");
            allForcedJobsField = AccessTools.Field(forcedWorkType, "allForcedJobs");
            hasForcedJobsField = AccessTools.Field(forcedWorkType, "hasForcedJobs");
            FieldInfo preparingField = AccessTools.Field(forcedWorkType, "preparing");
            hasForcedJobMethod = AccessTools.Method(forcedWorkType, "HasForcedJob", new[] { typeof(Pawn), typeof(bool) });
            getForcedJobMethod = AccessTools.Method(forcedWorkType, "GetForcedJob", new[] { typeof(Pawn) });
            allForcedJobsMethod = AccessTools.Method(forcedWorkType, "AllForcedJobs", Type.EmptyTypes);
            updatePawnForcedJobsMethod = AccessTools.Method(forcedWorkType, "UpdatePawnForcedJobs", new[] { typeof(Pawn), forcedJobsType });
            removeMethod = AccessTools.Method(forcedWorkType, "Remove", new[] { typeof(Pawn) });
            removeForcedJobMethod = AccessTools.Method(forcedWorkType, "RemoveForcedJob", new[] { typeof(Pawn) });
            exposeDataMethod = AccessTools.Method(forcedWorkType, "ExposeData", Type.EmptyTypes);

            jobPawnField = AccessTools.Field(forcedJobType, "pawn");
            jobCancelledField = AccessTools.Field(forcedJobType, "cancelled");
            jobTargetsField = AccessTools.Field(forcedJobType, "targets");
            jobTargetsCountProp = jobTargetsField?.FieldType?.GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
            jobActiveJobIdField = AccessTools.Field(forcedJobType, "activeJobId");
            forcedJobStartMethod = AccessTools.Method(forcedJobType, "Start", Type.EmptyTypes);
            continueJobMethod = AccessTools.Method(forcedJobType, "ContinueJob", new[] { typeof(Pawn), typeof(JobCondition) });
            expandThingTargetsMethod = AccessTools.Method(forcedJobType, "ExpandThingTargets", new[] { typeof(Map) });
            expandCellTargetsMethod = AccessTools.Method(forcedJobType, "ExpandCellTargets", new[] { typeof(Map) });
            contractTargetsMethod = AccessTools.Method(forcedJobType, "ContractTargets", new[] { typeof(Map) });

            thinkerForcedJobsField = AccessTools.Field(pawnAchtungThinkerType, "forcedJobs");
            forcedJobsCountField = AccessTools.Field(forcedJobsType, "count");

            return activateForceActionMethod != null
                && canForceWorkMethod != null
                && applyForceWorkMethod != null
                && canForceField != null
                && actionSelectedField != null
                && optionsField != null
                && forcedPawnsField != null
                && forcePawnField != null
                && forceCellField != null
                && forceWorkgiverField != null
                && startDraggingMethod != null
                && forcedWorkInstanceProp != null
                && allForcedJobsField != null
                && hasForcedJobsField != null
                && preparingField != null
                && hasForcedJobMethod != null
                && getForcedJobMethod != null
                && allForcedJobsMethod != null
                && updatePawnForcedJobsMethod != null
                && removeMethod != null
                && removeForcedJobMethod != null
                && exposeDataMethod != null
                && jobPawnField != null
                && jobCancelledField != null
                && jobTargetsField != null
                && jobTargetsCountProp != null
                && jobActiveJobIdField != null
                && forcedJobStartMethod != null
                && continueJobMethod != null
                && expandThingTargetsMethod != null
                && expandCellTargetsMethod != null
                && contractTargetsMethod != null
                && thinkerForcedJobsField != null
                && forcedJobsCountField != null;
        }

        private static void ApplyPatches(
            MethodInfo activateForceActionMethod,
            MethodInfo forcedJobStartMethod,
            MethodInfo continueJobMethod,
            MethodInfo removeMethod,
            MethodInfo removeForcedJobMethod,
            MethodInfo exposeDataMethod,
            MethodInfo gameUpdatePlayPostfix)
        {
            var harmony = new Harmony(HarmonyId);

            DraftOrderSync.Install(harmony);
            NativeOrders.Install(harmony);

            harmony.Patch(activateForceActionMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(ActivateForceAction_Prefix)));

            harmony.Patch(forcedJobStartMethod,
                postfix: new HarmonyMethod(typeof(Startup), nameof(ForcedJob_Start_Postfix)));

            harmony.Patch(continueJobMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(ContinueJob_Prefix)),
                finalizer: new HarmonyMethod(typeof(Startup), nameof(ContinueJob_Finalizer)));

            var removePrefix = new HarmonyMethod(typeof(Startup), nameof(ForcedWork_Remove_Prefix));
            var removePostfix = new HarmonyMethod(typeof(Startup), nameof(ForcedWork_Remove_Postfix));
            harmony.Patch(removeMethod, prefix: removePrefix, postfix: removePostfix);
            harmony.Patch(removeForcedJobMethod, prefix: removePrefix, postfix: removePostfix);

            harmony.Patch(exposeDataMethod,
                postfix: new HarmonyMethod(typeof(Startup), nameof(ForcedWork_ExposeData_Postfix)));

            if (gameUpdatePlayPostfix != null)
            {
                harmony.Patch(gameUpdatePlayPostfix,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(GameUpdatePlay_Prefix)));
            }

            MethodInfo doSingleTick = AccessTools.Method(typeof(TickManager), nameof(TickManager.DoSingleTick), Type.EmptyTypes);
            if (doSingleTick != null)
            {
                harmony.Patch(doSingleTick,
                    postfix: new HarmonyMethod(typeof(Startup), nameof(TickManager_DoSingleTick_Postfix)));
            }
        }

        // ColonyTogether 0.64 also patches the native shared force branch inside
        // ActivateForceAction. Keep using our guest relay: its payload carries the
        // drag's original map so the host can reject pawns that have since moved.
        private static bool ActivateForceAction_Prefix(object __instance, ref bool __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;

            if (!(bool)canForceField.GetValue(__instance))
            {
                __result = false;
                return false;
            }

            if ((bool)actionSelectedField.GetValue(__instance))
            {
                __result = true;
                return false;
            }

            actionSelectedField.SetValue(__instance, true);

            if (!TryPickForceOption(__instance, out WorkGiver_Scanner workgiver, out IntVec3 clickedCell)
                || workgiver.def == null)
            {
                __result = false;
                return false;
            }

            List<Pawn> validPawns = CollectValidClientPawns(__instance, workgiver, clickedCell);
            if (validPawns.Count == 0)
            {
                __result = false;
                return false;
            }

            int cellRadius = 0;
            WorkGiverDef def = workgiver.def;
            Action<int> onMove = radius => cellRadius = radius;
            Map origin = validPawns[0].Map;
            Action onUp = () => RequestForceWork(validPawns, origin, def, clickedCell, cellRadius);
            startDraggingMethod.Invoke(null, new object[] { validPawns[0], clickedCell, onMove, onUp });

            __result = true;
            return false;
        }

        private static bool TryPickForceOption(object multiOption, out WorkGiver_Scanner workgiver, out IntVec3 clickedCell)
        {
            workgiver = null;
            clickedCell = IntVec3.Invalid;

            var options = optionsField.GetValue(multiOption) as List<FloatMenuOption>;
            if (options == null)
                return false;

            foreach (FloatMenuOption opt in options)
            {
                if (opt == null || !forcedFloatOptionType.IsInstanceOfType(opt))
                    continue;

                var pawn = forcePawnField.GetValue(opt) as Pawn;
                var scanner = forceWorkgiverField.GetValue(opt) as WorkGiver_Scanner;
                var cell = (IntVec3)forceCellField.GetValue(opt);
                if (CanForceWork(pawn, scanner, cell))
                {
                    workgiver = scanner;
                    clickedCell = cell;
                    return true;
                }
            }

            return false;
        }

        private static List<Pawn> CollectValidClientPawns(object multiOption, WorkGiver_Scanner workgiver, IntVec3 clickedCell)
        {
            var forcedPawns = forcedPawnsField.GetValue(multiOption) as List<Pawn>;
            if (forcedPawns == null || forcedPawns.Count == 0)
                return new List<Pawn>();

            int localPlayer = Multiplayer.LocalPlayer;
            return forcedPawns
                .Where(p => p != null && CanForceWork(p, workgiver, clickedCell) && Multiplayer.CanControl(localPlayer, p))
                .Distinct()
                .OrderBy(p => p.thingIDNumber)
                .ToList();
        }

        private static bool CanForceWork(Pawn pawn, WorkGiver_Scanner workgiver, IntVec3 clickedCell)
        {
            if (pawn == null || workgiver == null)
                return false;

            return (bool)canForceWorkMethod.Invoke(null, new object[] { pawn, workgiver, clickedCell });
        }

        private static void RequestForceWork(List<Pawn> pawns, Map origin, WorkGiverDef workgiverDef, IntVec3 clickedCell, int cellRadius)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return;

            if (pawns == null || pawns.Count == 0 || DraftOrderSync.ExceedsBatchLimit(pawns.Count))
                return;

            Multiplayer.RequestAction(
                forceWorkActionId,
                2,
                new object[] { pawns, origin, workgiverDef, clickedCell, cellRadius },
                (status, result, reason) =>
                {
                    if (status == ActionStatus.Completed && result is false)
                    {
                        Messages.Message("No selected pawn could start that forced work.", MessageTypeDefOf.RejectInput, false);
                    }
                    else if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        Log.Warning("[MPCompat_Achtung] Force work request refused: " + reason);
                    }
                });
        }

        private static bool ForceWorkAction(List<Pawn> pawns, Map origin, WorkGiverDef workgiverDef, IntVec3 clickedCell, int cellRadius)
        {
            int player = Multiplayer.CurrentPlayer;
            MpPlayer caller = Multiplayer.Player(player);
            if (caller == null || caller.IsSpectator || origin == null || !Find.Maps.Contains(origin))
                return false;

            if (pawns == null || pawns.Count == 0 || pawns.Count > DraftOrderSync.MaxBatchPawns || !clickedCell.IsValid)
                return false;

            if (!(workgiverDef?.Worker is WorkGiver_Scanner scanner))
                return false;

            if (GetForcedWorkInstance() == null)
                return false;

            List<Pawn> authorized = FilterAuthorizedHostPawns(player, pawns, origin, clickedCell, out string firstRefusal);
            if (authorized.Count == 0)
            {
                if (!string.IsNullOrEmpty(firstRefusal))
                {
                    string message = firstRefusal;
                    Multiplayer.AsPlayer(player, () => Messages.Message(message, MessageTypeDefOf.RejectInput, false));
                }
                return false;
            }

            int initialExpansionCount = 1 + authorized.Count * 2;
            int maxRadius = Math.Max(0, (int)GenRadial.MaxRadialPatternRadius - 1);
            int clampedRadius = Mathf.Clamp(cellRadius, 0, maxRadius);
            bool anyApplied = false;

            foreach (Pawn pawn in authorized)
            {
                using (Multiplayer.ColonyScope(pawn.Faction))
                using (Multiplayer.MessagesFor(player))
                {
                    if (!CanForceWork(pawn, scanner, clickedCell))
                        continue;

                    bool wasDrafted = pawn.Drafted && pawn.drafter != null;
                    bool applied = false;
                    try
                    {
                        if (wasDrafted)
                            pawn.drafter.Drafted = false;
                        applied = (bool)applyForceWorkMethod.Invoke(
                            null,
                            new object[] { pawn, scanner, clickedCell, initialExpansionCount, clampedRadius });
                        anyApplied |= applied;
                    }
                    finally
                    {
                        if (!applied && wasDrafted && pawn.drafter != null)
                            pawn.drafter.Drafted = true;
                    }
                }
            }

            if (anyApplied)
            {
                SendForcedWorkNow();
            }

            return anyApplied;
        }

        private static List<Pawn> FilterAuthorizedHostPawns(int player, List<Pawn> pawns, Map origin, IntVec3 clickedCell, out string firstRefusal)
        {
            firstRefusal = null;
            var authorized = new List<Pawn>();

            IEnumerable<Pawn> candidates = pawns
                .Where(p => p != null && p.Spawned && p.Map == origin && !p.Dead && !p.Downed && clickedCell.InBounds(p.Map))
                .Distinct()
                .OrderBy(p => p.thingIDNumber);

            foreach (Pawn pawn in candidates)
            {
                string refusal = Multiplayer.ControlRefusal(player, pawn);
                if (refusal.Length == 0)
                {
                    authorized.Add(pawn);
                }
                else if (firstRefusal == null)
                {
                    firstRefusal = refusal;
                }
            }

            return authorized;
        }

        private static void ForcedJob_Start_Postfix()
        {
            if (Multiplayer.InSession && Multiplayer.IsHost)
            {
                SendForcedWorkNow();
            }
        }

        // In-place multiplayer loads can replace ForcedWork's dictionary while
        // Pawn_AchtungThinker still points to a previous list. ContinueJob reads
        // that list, but removes from the dictionary. If the key is gone it can
        // retry the same job forever. Rebind only the current host pawn.
        private static void AlignHostQueue(object forcedWork, Pawn pawn)
        {
            if (pawn.thinker == null || !pawnAchtungThinkerType.IsInstanceOfType(pawn.thinker)
                || allForcedJobsField.GetValue(forcedWork) is not IDictionary queues)
                return;

            var cached = thinkerForcedJobsField.GetValue(pawn.thinker);
            var active = queues[pawn];
            if (active == null && cached != null && (int)forcedJobsCountField.GetValue(cached) == 0)
                return;
            if (active == null || !ReferenceEquals(active, cached))
                updatePawnForcedJobsMethod.Invoke(forcedWork, new[] { pawn, active ?? Activator.CreateInstance(forcedJobsType) });
        }

        private static void ContinueJob_Prefix(Pawn pawn, out ContinueJobState __state)
        {
            __state = default;
            if (!Multiplayer.InSession || !Multiplayer.IsHost || pawn == null)
                return;

            IDisposable scope = pawn.Faction != null && pawn.Faction.IsPlayer
                ? Multiplayer.ColonyScope(pawn.Faction)
                : null;

            __state.ColonyScope = scope;
            object forcedWork = GetForcedWorkInstance();
            if (forcedWork == null)
                return;

            AlignHostQueue(forcedWork, pawn);
            object jobBefore = getForcedJobMethod.Invoke(forcedWork, new object[] { pawn });
            __state = new ContinueJobState
            {
                ColonyScope = scope,
                ForcedWork = forcedWork,
                AllCount = GetDictionaryCount(forcedWork),
                JobBefore = jobBefore,
                TargetsBefore = GetTargetCount(jobBefore),
                ActiveJobIdBefore = jobBefore != null ? (int)jobActiveJobIdField.GetValue(jobBefore) : -1,
                Tracking = true
            };
        }

        private static void ContinueJob_Finalizer(Pawn pawn, ContinueJobState __state)
        {
            __state.ColonyScope?.Dispose();

            if (!__state.Tracking || __state.ForcedWork == null || pawn == null)
                return;

            try
            {
                object jobAfter = getForcedJobMethod.Invoke(__state.ForcedWork, new object[] { pawn });
                int allCountAfter = GetDictionaryCount(__state.ForcedWork);
                int targetsAfter = GetTargetCount(jobAfter);
                int activeJobIdAfter = jobAfter != null ? (int)jobActiveJobIdField.GetValue(jobAfter) : -1;

                if (allCountAfter != __state.AllCount
                    || !ReferenceEquals(jobAfter, __state.JobBefore)
                    || targetsAfter != __state.TargetsBefore
                    || activeJobIdAfter != __state.ActiveJobIdBefore)
                {
                    Multiplayer.SendNow(__state.ForcedWork);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_Achtung] Failed to sync ForcedWork after ContinueJob: " + ex.Message);
            }
        }

        private static void ForcedWork_Remove_Prefix(object __instance, Pawn pawn, out bool __state)
        {
            __state = Multiplayer.InSession
                && Multiplayer.IsHost
                && __instance != null
                && pawn != null
                && HasForcedJobIgnoringPreparing(__instance, pawn);
        }

        private static void ForcedWork_Remove_Postfix(object __instance, bool __state)
        {
            if (__state && __instance != null)
            {
                Multiplayer.SendNow(__instance);
            }
        }

        private static bool GameUpdatePlay_Prefix()
        {
            return !Multiplayer.InSession;
        }

        private static void TickManager_DoSingleTick_Postfix()
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return;

            TickManager tickManager = Find.TickManager;
            if (tickManager == null || tickManager.TicksGame % HostWorkIntervalTicks != 0)
                return;

            object forcedWork = GetForcedWorkInstance();
            if (forcedWork == null || !(bool)hasForcedJobsField.GetValue(forcedWork))
                return;

            Array jobs = allForcedJobsMethod.Invoke(forcedWork, null) as Array;
            if (jobs == null || jobs.Length == 0)
                return;

            bool changed = false;
            foreach (object job in jobs)
            {
                changed |= ProcessHostForcedJob(job);
            }

            if (changed)
            {
                Multiplayer.SendNow(forcedWork);
            }
        }

        private static bool ProcessHostForcedJob(object job)
        {
            if (job == null || (bool)jobCancelledField.GetValue(job))
                return false;

            var pawn = jobPawnField.GetValue(job) as Pawn;
            Map map = pawn?.Map;
            if (map == null)
                return false;

            bool changed = false;
            try
            {
                using (Multiplayer.ColonyScope(pawn.Faction))
                {
                    changed |= DrainIntEnumerator(expandThingTargetsMethod.Invoke(job, new object[] { map }) as IEnumerator<int>);

                    if (!(bool)jobCancelledField.GetValue(job))
                    {
                        changed |= DrainIntEnumerator(expandCellTargetsMethod.Invoke(job, new object[] { map }) as IEnumerator<int>);
                    }

                    if (!(bool)jobCancelledField.GetValue(job))
                    {
                        int before = GetTargetCount(job);
                        DrainEnumerator(contractTargetsMethod.Invoke(job, new object[] { map }) as IEnumerator);
                        if (GetTargetCount(job) != before)
                        {
                            changed = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_Achtung] Error updating forced work targets: " + ex.Message);
            }

            return changed;
        }

        private static void ForcedWork_ExposeData_Postfix(object __instance)
        {
            if (Scribe.mode != LoadSaveMode.PostLoadInit || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return;

            try
            {
                if (forcedWorkInstanceProp.CanWrite)
                {
                    forcedWorkInstanceProp.SetValue(null, __instance);
                }

                var activePawns = new HashSet<Pawn>();
                if (allForcedJobsField.GetValue(__instance) is IDictionary dict)
                {
                    foreach (DictionaryEntry entry in dict)
                    {
                        if (entry.Key is Pawn pawn && entry.Value != null)
                        {
                            activePawns.Add(pawn);
                            updatePawnForcedJobsMethod.Invoke(__instance, new[] { pawn, entry.Value });
                        }
                    }
                }

                RefreshClearedThinkers(__instance, activePawns);
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_Achtung] Failed to refresh client forced-work replica: " + ex.Message);
            }
        }

        private static void RefreshClearedThinkers(object forcedWork, HashSet<Pawn> activePawns)
        {
            List<Map> maps = Find.Maps;
            if (maps == null)
                return;

            foreach (Map map in maps)
            {
                IReadOnlyList<Pawn> pawns = map?.mapPawns?.AllPawns;
                if (pawns == null)
                    continue;

                foreach (Pawn pawn in pawns)
                {
                    if (pawn?.thinker == null || !pawnAchtungThinkerType.IsInstanceOfType(pawn.thinker))
                        continue;

                    if (activePawns.Contains(pawn))
                        continue;

                    object currentJobs = thinkerForcedJobsField.GetValue(pawn.thinker);
                    if (currentJobs != null && (int)forcedJobsCountField.GetValue(currentJobs) > 0)
                    {
                        updatePawnForcedJobsMethod.Invoke(forcedWork, new[] { pawn, Activator.CreateInstance(forcedJobsType) });
                    }
                }
            }
        }

        private static bool DrainIntEnumerator(IEnumerator<int> enumerator)
        {
            if (enumerator == null)
                return false;

            bool changed = false;
            using (enumerator)
            {
                while (enumerator.MoveNext())
                {
                    if (enumerator.Current > 0)
                    {
                        changed = true;
                    }
                }
            }
            return changed;
        }

        private static void DrainEnumerator(IEnumerator enumerator)
        {
            if (enumerator == null)
                return;

            try
            {
                while (enumerator.MoveNext())
                {
                }
            }
            finally
            {
                (enumerator as IDisposable)?.Dispose();
            }
        }

        private static object GetForcedWorkInstance()
        {
            return forcedWorkInstanceProp.GetValue(null);
        }

        private static void SendForcedWorkNow()
        {
            object forcedWork = GetForcedWorkInstance();
            if (forcedWork != null)
            {
                Multiplayer.SendNow(forcedWork);
            }
        }

        private static bool HasForcedJobIgnoringPreparing(object forcedWork, Pawn pawn)
        {
            return (bool)hasForcedJobMethod.Invoke(forcedWork, new object[] { pawn, true });
        }

        private static int GetDictionaryCount(object forcedWork)
        {
            return allForcedJobsField.GetValue(forcedWork) is IDictionary dict ? dict.Count : 0;
        }

        private static int GetTargetCount(object forcedJob)
        {
            if (forcedJob == null)
                return 0;

            object targets = jobTargetsField.GetValue(forcedJob);
            return targets != null ? (int)jobTargetsCountProp.GetValue(targets) : 0;
        }
    }
}
