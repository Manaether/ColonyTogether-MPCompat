using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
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

        private struct OptimisticEntry
        {
            public int Priority;
            public long ExpiresAtMs;
        }

        private static readonly Dictionary<(int PawnId, string WorkDef), OptimisticEntry> optimistic =
            new Dictionary<(int, string), OptimisticEntry>();

        private static AccessTools.FieldRef<Pawn_WorkSettings, Pawn> ownerField;
        private static AccessTools.FieldRef<Pawn_WorkSettings, DefMap<WorkTypeDef, int>> prioritiesField;
        private static Func<Pawn, bool> worksCheck;
        private static Func<Pawn, WorkTypeDef, int, int> hoursShown;
        private static string setPriorityActionId;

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

            if (rawMethod == null || getMethod == null || worksMethod == null || shownMethod == null || TargetSetPriority == null)
            {
                Log.Error("[MPCompat_LfsWork] Expected UIRethemed.Work members are missing; hooks were not installed.");
                return;
            }

            if (!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)))
            {
                Log.Error("[MPCompat_LfsWork] Required RimworldMultiplayer.Api ControlRefusal support is unavailable.");
                return;
            }

            setPriorityActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(SetWorkPriorityAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(setPriorityActionId))
            {
                Log.Error("[MPCompat_LfsWork] Failed to register SetWorkPriorityAction.");
                return;
            }

            ownerField = AccessTools.FieldRefAccess<Pawn_WorkSettings, Pawn>("pawn");
            prioritiesField = AccessTools.FieldRefAccess<Pawn_WorkSettings, DefMap<WorkTypeDef, int>>("priorities");
            worksCheck = (Func<Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, bool>), worksMethod);
            hoursShown = (Func<Pawn, WorkTypeDef, int, int>)Delegate.CreateDelegate(typeof(Func<Pawn, WorkTypeDef, int, int>), shownMethod);

            var harmony = new Harmony("mpcompat.lfs.work");

            harmony.Patch(rawMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Raw_Prefix)));
            harmony.Patch(getMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(Get_Prefix)));

            var transpiler = new HarmonyMethod(typeof(Startup), nameof(RelaySetPriority_Transpiler));
            if (writeMethod != null) harmony.Patch(writeMethod, transpiler: transpiler);
            if (writeDayMethod != null) harmony.Patch(writeDayMethod, transpiler: transpiler);
            if (restoreMethod != null) harmony.Patch(restoreMethod, transpiler: transpiler);
            if (rescaleMethod != null) harmony.Patch(rescaleMethod, transpiler: transpiler);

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

        private static void SetWorkPriorityAction(Pawn pawn, WorkTypeDef work, int priority)
        {
            string refusal = Multiplayer.ControlRefusal(Multiplayer.CurrentPlayer, pawn);
            if (refusal.Length != 0)
                throw new InvalidOperationException(refusal);

            if (pawn.workSettings == null || !pawn.workSettings.EverWork || pawn.WorkTypeIsDisabled(work))
                throw new InvalidOperationException("Pawn cannot perform that work type.");

            int clamped = Mathf.Clamp(priority, 0, 9);
            pawn.workSettings.SetPriority(work, clamped);
        }

        private static void SetPriority(Pawn_WorkSettings settings, WorkTypeDef work, int priority)
        {
            if (settings == null || work == null)
                return;

            if (!Multiplayer.InSession || Multiplayer.IsHost)
            {
                settings.SetPriority(work, priority);
                return;
            }

            Pawn pawn = ownerField(settings);
            if (pawn == null || !Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn))
                return;

            int clamped = Mathf.Clamp(priority, 0, 9);
            long expiresAt = Environment.TickCount64 + OptimisticTtlMs;
            var key = (pawn.thingIDNumber, work.defName);
            optimistic[key] = new OptimisticEntry
            {
                Priority = clamped,
                ExpiresAtMs = expiresAt
            };

            Multiplayer.RequestAction(
                setPriorityActionId,
                1,
                new object[] { pawn, work, clamped },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        if (optimistic.TryGetValue(key, out OptimisticEntry cur)
                            && cur.Priority == clamped && cur.ExpiresAtMs == expiresAt)
                        {
                            optimistic.Remove(key);
                        }
                        Log.Warning("[MPCompat_LfsWork] Work priority change refused: " + reason);
                    }
                });
        }

        private static bool TryGetOptimistic(Pawn_WorkSettings settings, WorkTypeDef work, out int priority)
        {
            priority = 0;
            if (optimistic.Count == 0 || !Multiplayer.InSession || Multiplayer.IsHost || settings == null || work == null)
                return false;

            Pawn pawn = ownerField(settings);
            if (pawn == null)
                return false;

            var key = (pawn.thingIDNumber, work.defName);
            if (!optimistic.TryGetValue(key, out OptimisticEntry entry))
                return false;

            int real = prioritiesField(settings)?[work] ?? settings.GetPriority(work);
            if (real == entry.Priority || Environment.TickCount64 > entry.ExpiresAtMs)
            {
                optimistic.Remove(key);
                return false;
            }

            priority = entry.Priority;
            return true;
        }

        private static bool Raw_Prefix(Pawn_WorkSettings settings, WorkTypeDef work, ref int __result)
        {
            if (TryGetOptimistic(settings, work, out int value))
            {
                __result = value;
                return false;
            }
            return true;
        }

        private static bool Get_Prefix(Pawn pawn, WorkTypeDef work, ref int __result)
        {
            if (pawn == null || work == null || !worksCheck(pawn))
                return true;

            if (TryGetOptimistic(pawn.workSettings, work, out int value))
            {
                __result = hoursShown(pawn, work, value);
                return false;
            }
            return true;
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
