using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsMainBar
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.mainbar";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.MainBar";

        private static readonly string[] LocalWindows =
        {
            "UIRethemed.MainBar.ButtonColorPicker",
            "UIRethemed.MainBar.IconPicker",
            "UIRethemed.MainBar.ScenarioWindow",
            "UIRethemed.MainBar.SearchCard"
        };

        private static readonly MethodInfo DaysPassedGetter =
            AccessTools.PropertyGetter(typeof(GenDate), nameof(GenDate.DaysPassed));

        private static readonly MethodInfo ColonyDaysPassedMethod =
            AccessTools.Method(typeof(Startup), nameof(ColonyDaysPassed), Type.EmptyTypes);

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type barControlsType = AccessTools.TypeByName("UIRethemed.MainBar.BarControls");
            if (barControlsType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            foreach (string typeName in LocalWindows)
            {
                Type type = AccessTools.TypeByName(typeName);
                if (type == null || type.IsAbstract || !typeof(Window).IsAssignableFrom(type))
                    continue;

                string res = Multiplayer.RegisterWindowRule(type, "local");
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning($"[MPCompat_LfsMainBar] Failed to register local window rule for {typeName}: {res}");
                }
            }

            var harmony = new Harmony(HarmonyId);

            if (DaysPassedGetter != null && ColonyDaysPassedMethod != null)
            {
                var daysTranspiler = new HarmonyMethod(typeof(Startup), nameof(DaysPassed_Transpiler));
                Type dateCardType = AccessTools.TypeByName("UIRethemed.MainBar.DateCard");
                MethodInfo dateCardSet = dateCardType != null
                    ? AccessTools.Method(dateCardType, "Set", new[] { typeof(long), typeof(Vector2) })
                    : null;
                if (dateCardSet != null)
                {
                    harmony.Patch(dateCardSet, transpiler: daysTranspiler);
                }

                MethodInfo dateTip = AccessTools.Method(barControlsType, "DateTip", Type.EmptyTypes);
                if (dateTip != null)
                {
                    harmony.Patch(dateTip, transpiler: daysTranspiler);
                }
            }

            ClockSpeedBridge.Init();
            if (!ClockSpeedBridge.HasBridge)
            {
                Log.Message("[MPCompat_LfsMainBar] Local window rules and colony DaysPassed hook installed (ColonyClockOwnSpeed bridge unavailable).");
                return;
            }

            MethodInfo currentSpeedGetter = AccessTools.PropertyGetter(barControlsType, "CurrentSpeed");
            if (currentSpeedGetter == null)
            {
                Log.Warning("[MPCompat_LfsMainBar] BarControls.CurrentSpeed getter not found; speed display hook skipped.");
                return;
            }

            harmony.Patch(currentSpeedGetter, postfix: new HarmonyMethod(typeof(Startup), nameof(CurrentSpeed_Postfix)));
            Log.Message("[MPCompat_LfsMainBar] Local window rules, colony DaysPassed hook, and own-clock speed display hook installed.");
        }

        public static int ColonyDaysPassed()
        {
            return Multiplayer.InSession ? GenDate.DaysPassedSinceSettle : GenDate.DaysPassed;
        }

        private static IEnumerable<CodeInstruction> DaysPassed_Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && Equals(ins.operand, DaysPassedGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = ColonyDaysPassedMethod;
                    replaced++;
                }
                yield return ins;
            }

            if (replaced == 0)
            {
                Log.Warning($"[MPCompat_LfsMainBar] No GenDate.DaysPassed calls found in {original?.DeclaringType?.FullName}.{original?.Name}.");
            }
        }

        private static void CurrentSpeed_Postfix(ref TimeSpeed __result)
        {
            if (!Multiplayer.InSession || Find.TickManager == null || Find.TickManager.ForcePaused)
                return;

            if (ClockSpeedBridge.TryGetOwnSpeed(out int speed) && speed >= 0 && speed <= 4)
            {
                __result = (TimeSpeed)speed;
            }
        }
    }
}
