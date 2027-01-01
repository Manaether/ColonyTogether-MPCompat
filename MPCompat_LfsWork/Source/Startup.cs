using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using HarmonyLib;
using MPCompat.Shared;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsWork
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const long OptimisticTtlMs = 5000L;

        private sealed class PendingDay
        {
            public int[] Day;
            public bool Uniform;
            public long ExpiresAtMs;
            public LfsPreviewScope Scope;
        }

        // Per-pawn previews never write the client's serialized schedule. Pawn references
        // also prevent a pending edit from following a reused ID across save loads.
        private static readonly ConditionalWeakTable<Pawn, Dictionary<WorkTypeDef, PendingDay>> previews = new();

        private static AccessTools.FieldRef<Pawn_WorkSettings, Pawn> ownerField;
        private static Func<Pawn, bool> worksCheck;
        private static Func<Pawn, WorkTypeDef, int, int> hoursShown;
        private static Func<Pawn, WorkTypeDef, int[]> dayOf;
        private static Func<Pawn, WorkTypeDef, int[]> dayCopy;
        private static Func<Pawn, WorkTypeDef, int[], bool> writeDay;
        private static Func<int, bool> viewed;
        private static Func<IEnumerable<Pawn>> playerPawns;
        private static Func<int, int, int, int> remap;
        private static Action ready;
        private static Action setDirty;
        private static Action<Pawn, WorkTypeDef> note;
        private static Type schedulesType;
        private static string setDayActionId;

        private static readonly MethodInfo TargetSetPriority = AccessTools.Method(
            typeof(Pawn_WorkSettings),
            nameof(Pawn_WorkSettings.SetPriority),
            new[] { typeof(WorkTypeDef), typeof(int) });

        private static readonly MethodInfo RelaySetPriority = AccessTools.Method(
            typeof(Startup),
            nameof(SetPriority),
            new[] { typeof(Pawn_WorkSettings), typeof(WorkTypeDef), typeof(int) });

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 5)
                return;

            Type prioritiesType = AccessTools.TypeByName("UIRethemed.Work.Priorities");
            Type hoursType = AccessTools.TypeByName("UIRethemed.Work.Hours");
            if (prioritiesType == null || hoursType == null)
                return;

            MethodInfo rawMethod = AccessTools.Method(prioritiesType, "Raw", new[] { typeof(Pawn_WorkSettings), typeof(WorkTypeDef) });
            MethodInfo getMethod = AccessTools.Method(prioritiesType, "Get", new[] { typeof(Pawn), typeof(WorkTypeDef) });
            MethodInfo worksMethod = AccessTools.Method(prioritiesType, "Works", new[] { typeof(Pawn) });
            MethodInfo shownMethod = AccessTools.Method(hoursType, "Shown", new[] { typeof(Pawn), typeof(WorkTypeDef), typeof(int) });
            MethodInfo rescaleMethod = AccessTools.Method(prioritiesType, "Rescale", new[] { typeof(int), typeof(int) });

            MethodInfo writeMethod = AccessTools.Method(hoursType, "Write", new[] { typeof(Pawn), typeof(WorkTypeDef), typeof(int) });
            MethodInfo writeDayMethod = AccessTools.Method(hoursType, "WriteDay", new[] { typeof(Pawn), typeof(WorkTypeDef), typeof(int[]) });
            MethodInfo restoreMethod = AccessTools.Method(hoursType, "Restore", new[] { typeof(Pawn), typeof(WorkTypeDef), typeof(int), typeof(int[]) });

            schedulesType = AccessTools.TypeByName("UIRethemed.Work.WorkSchedules");
            MethodInfo rescaleDays = schedulesType == null ? null : AccessTools.Method(schedulesType, "Rescale", new[] { typeof(int), typeof(int) });
            MethodInfo removeMethod = AccessTools.Method(hoursType, "Remove", new[] { typeof(Pawn), typeof(WorkTypeDef) });
            MethodInfo dayMethod = AccessTools.Method(hoursType, "Day", new[] { typeof(Pawn), typeof(WorkTypeDef) });

            if (rawMethod == null || getMethod == null || worksMethod == null || shownMethod == null || TargetSetPriority == null
                || writeMethod == null || writeDayMethod == null || restoreMethod == null || removeMethod == null
                || dayMethod == null || rescaleDays == null || rescaleMethod == null)
            {
                Log.Error("[MPCompat_LfsWork] Expected UIRethemed.Work members are missing; hooks were not installed.");
                return;
            }

            if (!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)))
            {
                Log.Error("[MPCompat_LfsWork] Required RimworldMultiplayer.Api ControlRefusal support is unavailable.");
                return;
            }

            try
            {
                ownerField = AccessTools.FieldRefAccess<Pawn_WorkSettings, Pawn>("pawn");
                worksCheck = worksMethod.CreateDelegate<Func<Pawn, bool>>();
                hoursShown = shownMethod.CreateDelegate<Func<Pawn, WorkTypeDef, int, int>>();
                writeDay = writeDayMethod.CreateDelegate<Func<Pawn, WorkTypeDef, int[], bool>>();
                dayOf = Bind<Func<Pawn, WorkTypeDef, int[]>>(hoursType, "DayOf");
                dayCopy = Bind<Func<Pawn, WorkTypeDef, int[]>>(hoursType, "DayCopy");
                viewed = Bind<Func<int, bool>>(hoursType, "Viewed");
                ready = Bind<Action>(hoursType, "Ready");
                playerPawns = Bind<Func<IEnumerable<Pawn>>>(prioritiesType, "PlayerPawns");
                remap = Bind<Func<int, int, int, int>>(prioritiesType, "Remap");
                setDirty = Bind<Action>(AccessTools.TypeByName("UIRethemed.Work.WorkData"), "SetDirty");
                note = Bind<Action<Pawn, WorkTypeDef>>(AccessTools.TypeByName("UIRethemed.Work.PriorityJournal"), "Note");
            }
            catch (Exception ex)
            {
                Log.Error("[MPCompat_LfsWork] Cannot bind schedule methods: " + ex.Message);
                return;
            }

            setDayActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(SetWorkDayAction),
                version: 2,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(setDayActionId) || setDayActionId.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            {
                Log.Error("[MPCompat_LfsWork] Failed to register SetWorkDayAction.");
                return;
            }

            var harmony = new Harmony("mpcompat.lfs.work");

            harmony.Patch(rawMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Raw_Prefix)));
            harmony.Patch(getMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Get_Prefix)));

            harmony.Patch(dayMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Day_Prefix)));
            harmony.Patch(writeMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Write_Prefix)));
            harmony.Patch(writeDayMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(WriteDay_Prefix)));
            harmony.Patch(restoreMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Restore_Prefix)));
            harmony.Patch(removeMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Remove_Prefix)));
            harmony.Patch(rescaleDays, prefix: new HarmonyMethod(typeof(Startup), nameof(RescaleDays_Prefix)));
            harmony.Patch(rescaleMethod, transpiler: new HarmonyMethod(typeof(Startup), nameof(RelaySetPriority_Transpiler)));

            // Optional: keep stock work template initialization local on clients (same as upstream LfsWorkMultiplayer).
            Type templateType = AccessTools.TypeByName("UIRethemed.Work.WorkTemplate");
            Type templateDefType = AccessTools.TypeByName("UIRethemed.Work.WorkTemplateDef");
            if (templateType != null && templateDefType != null && typeof(Def).IsAssignableFrom(templateDefType))
            {
                MethodInfo madeFrom = AccessTools.DeclaredMethod(templateType, "MadeFrom", new[] { templateDefType });
                if (madeFrom != null && madeFrom.IsStatic && madeFrom.ReturnType == templateType)
                {
                    harmony.Patch(
                        madeFrom,
                        prefix: new HarmonyMethod(typeof(Startup), nameof(BeginLocalScope)),
                        finalizer: new HarmonyMethod(typeof(Startup), nameof(EndLocalScope)));
                }
            }

            Log.Message("[MPCompat_LfsWork] Public RimworldMultiplayer.Api work priority hooks installed.");
        }

        private static void BeginLocalScope(out IDisposable __state)
        {
            __state = Multiplayer.InSession && !Multiplayer.IsHost ? Multiplayer.LocalScope() : null;
        }

        private static void EndLocalScope(IDisposable __state)
        {
            __state?.Dispose();
        }

        private static T Bind<T>(Type type, string name) where T : Delegate
        {
            var method = type == null ? null : AccessTools.Method(type, name);
            return method?.CreateDelegate<T>() ?? throw new MissingMethodException(type?.FullName, name);
        }

        private static bool IsClient => Multiplayer.InSession && !Multiplayer.IsHost;

        private static int[] UniformDay(int priority)
        {
            var day = new int[24];
            Array.Fill(day, priority);
            return day;
        }

        private static bool ValidDay(int[] day) =>
            day != null && day.Length == 24 && Array.TrueForAll(day, p => p >= 0 && p <= 9);

        private static int SetWorkDayAction(Pawn pawn, WorkTypeDef work, int[] expected, int[] desired, bool removeHours)
        {
            string refusal = Multiplayer.ControlRefusal(Multiplayer.CurrentPlayer, pawn);
            if (refusal.Length != 0)
                throw new InvalidOperationException(refusal);

            if (!worksCheck(pawn) || pawn.WorkTypeIsDisabled(work))
                throw new InvalidOperationException("Pawn cannot perform that work type.");
            if (!ValidDay(expected) || !ValidDay(desired))
                throw new InvalidOperationException("Invalid 24-hour work schedule.");

            var schedules = Current.Game?.GetComponent(schedulesType);
            if (schedules == null)
                throw new InvalidOperationException("Work schedules unavailable.");

            // Compare the entire previous day, not the current hour. Rapid edits chain
            // against the previous preview and cannot overwrite a concurrent change.
            if (!expected.AsSpan().SequenceEqual(dayOf(pawn, work)))
                throw new InvalidOperationException("Work schedule changed. Please retry.");

            // Removing a schedule keeps the host's active priority, even across an
            // hour boundary. A deliberate whole-day edit keeps the chosen value.
            bool wasScheduled = dayCopy(pawn, work) != null;
            if (removeHours)
            {
                if (!wasScheduled)
                    throw new InvalidOperationException("The schedule has already been removed.");
                desired = UniformDay(expected[CurrentHour(pawn)]);
            }

            // WriteDay removes uniform schedules and applies the active hour otherwise.
            if (writeDay(pawn, work, desired))
            {
                setDirty();
                if (wasScheduled || !Array.TrueForAll(desired, p => p == desired[0]))
                    Multiplayer.SendNow(schedules);
            }
            return removeHours ? desired[0] : -1;
        }

        private static bool RequestDay(Pawn pawn, WorkTypeDef work, int[] desired, bool removeHours = false)
        {
            var scope = LfsPreviewScope.Capture();
            if (!scope.HasValue || !ValidDay(desired) || !worksCheck(pawn) || !Multiplayer.CanControl(scope.Value.Slot, pawn))
                return false;
            int[] expected = dayOf(pawn, work);
            bool uniform = Array.TrueForAll(desired, value => value == desired[0]);
            if (expected.AsSpan().SequenceEqual(desired) && (!uniform || dayCopy(pawn, work) == null))
                return false;

            var pending = new PendingDay
            {
                Day = (int[])desired.Clone(),
                Uniform = uniform,
                ExpiresAtMs = Environment.TickCount64 + OptimisticTtlMs,
                Scope = scope.Value
            };
            var jobs = previews.GetOrCreateValue(pawn);
            jobs[work] = pending;

            Multiplayer.RequestAction(
                setDayActionId,
                2,
                new object[] { pawn, work, expected, pending.Day, removeHours },
                (status, result, reason) =>
                {
                    if (status == ActionStatus.Pending || !pending.Scope.IsCurrent())
                        return;
                    if (status == ActionStatus.Completed && removeHours && result is int retained
                        && retained != pending.Day[0] && jobs.TryGetValue(work, out var latest) && latest == pending)
                    {
                        pending.Day = UniformDay(retained);
                        setDirty();
                    }
                    else if (status == ActionStatus.Rejected || status == ActionStatus.Faulted || status == ActionStatus.Uncertain)
                    {
                        if (jobs.TryGetValue(work, out var cur) && cur == pending)
                        {
                            jobs.Remove(work);
                            setDirty();
                        }
                        Log.Warning("[MPCompat_LfsWork] Work schedule change refused: " + reason);
                    }
                });
            return true;
        }

        private static bool Write_Prefix(Pawn pawn, WorkTypeDef work, int priority, ref bool __result)
        {
            if (!IsClient)
                return true;
            ready();
            int[] day = dayOf(pawn, work);
            for (int i = 0; i < day.Length; i++)
                if (viewed(i))
                    day[i] = priority;
            __result = RequestDay(pawn, work, day);
            return false;
        }

        private static bool WriteDay_Prefix(Pawn pawn, WorkTypeDef work, int[] day, ref bool __result)
        {
            if (!IsClient)
                return true;
            __result = RequestDay(pawn, work, day);
            return false;
        }

        private static bool Restore_Prefix(Pawn pawn, WorkTypeDef work, int priority, int[] day)
        {
            if (!IsClient)
                return true;
            RequestDay(pawn, work, day ?? UniformDay(priority));
            return false;
        }

        private static bool Remove_Prefix(Pawn pawn, WorkTypeDef work, ref bool __result)
        {
            if (!IsClient)
                return true;
            __result = false;
            int[] day = dayCopy(pawn, work);
            if (day != null)
            {
                note(pawn, work);
                __result = RequestDay(pawn, work, UniformDay(day[CurrentHour(pawn)]), removeHours: true);
            }
            return false;
        }

        private static int CurrentHour(Pawn pawn) => Mathf.Clamp(GenLocalDate.HourOfDay(pawn), 0, 23);

        // Priorities.Rescale handles scalar priorities before WorkSchedules.Rescale.
        // Leave scheduled entries to the latter so each work type is sent once.
        private static void SetPriority(Pawn_WorkSettings settings, WorkTypeDef work, int priority)
        {
            if (!IsClient)
            {
                settings.SetPriority(work, priority);
                return;
            }

            Pawn pawn = ownerField(settings);
            if (pawn != null && dayCopy(pawn, work) == null)
                RequestDay(pawn, work, UniformDay(priority));
        }

        private static bool RescaleDays_Prefix(int from, int to)
        {
            if (!IsClient)
                return true;
            foreach (var pawn in playerPawns())
            {
                foreach (var work in DefDatabase<WorkTypeDef>.AllDefsListForReading)
                {
                    int[] day = dayCopy(pawn, work);
                    if (day == null || pawn.WorkTypeIsDisabled(work))
                        continue;
                    for (int i = 0; i < day.Length; i++)
                        day[i] = remap(day[i], from, to);
                    RequestDay(pawn, work, day);
                }
            }
            return false;
        }

        private static PendingDay Preview(Pawn pawn, WorkTypeDef work)
        {
            if (pawn == null || work == null || !IsClient || !previews.TryGetValue(pawn, out var jobs)
                || !jobs.TryGetValue(work, out var pending))
                return null;
            if (Environment.TickCount64 <= pending.ExpiresAtMs && pending.Scope.IsCurrent())
                return pending;
            jobs.Remove(work);
            return null;
        }

        private static bool Day_Prefix(Pawn pawn, WorkTypeDef work, ref int[] __result)
        {
            var pending = Preview(pawn, work);
            if (pending == null)
                return true;
            __result = pending.Uniform ? null : pending.Day;
            return false;
        }

        private static bool Raw_Prefix(Pawn_WorkSettings settings, WorkTypeDef work, ref int __result)
        {
            Pawn pawn = settings == null ? null : ownerField(settings);
            var pending = Preview(pawn, work);
            if (pending == null)
                return true;
            __result = pending.Uniform ? pending.Day[0] : pending.Day[CurrentHour(pawn)];
            return false;
        }

        private static bool Get_Prefix(Pawn pawn, WorkTypeDef work, ref int __result)
        {
            var pending = Preview(pawn, work);
            if (pending == null || !worksCheck(pawn))
                return true;
            __result = hoursShown(pawn, work, pending.Uniform ? pending.Day[0] : pending.Day[CurrentHour(pawn)]);
            return false;
        }

        private static IEnumerable<CodeInstruction> RelaySetPriority_Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            var list = new List<CodeInstruction>(instructions);

            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if ((ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call)
                    && Equals(ins.operand, TargetSetPriority))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = RelaySetPriority;
                    replaced++;
                }
            }

            if (replaced == 0)
            {
                Log.Warning($"[MPCompat_LfsWork] Transpiler found no SetPriority calls in {original?.DeclaringType?.FullName}.{original?.Name}.");
            }

            return list;
        }
    }
}
