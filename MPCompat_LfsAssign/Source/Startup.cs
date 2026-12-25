using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsAssign
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.assign";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Assign";

        private static readonly string[] PolicyKindTypes =
        {
            "UIRethemed.Assign.PolicyKind+ApparelKind",
            "UIRethemed.Assign.PolicyKind+FoodKind",
            "UIRethemed.Assign.PolicyKind+DrugKind",
            "UIRethemed.Assign.PolicyKind+ReadingKind"
        };

        private static MethodInfo keyGetter;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type policyKindType = AccessTools.TypeByName("UIRethemed.Assign.PolicyKind");
            if (policyKindType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            Type assignHelpType = AccessTools.TypeByName("UIRethemed.Assign.AssignHelp");
            if (assignHelpType != null && !assignHelpType.IsAbstract && typeof(Window).IsAssignableFrom(assignHelpType))
            {
                string res = Multiplayer.RegisterWindowRule(assignHelpType, "local");
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning("[MPCompat_LfsAssign] Failed to register AssignHelp as local: " + res);
                }
            }

            PolicyBridge.Init();
            if (!PolicyBridge.HasBridge)
            {
                Log.Warning("[MPCompat_LfsAssign] ColonyTogether policy bridge unavailable; policy filters were not installed.");
                return;
            }

            keyGetter = AccessTools.PropertyGetter(policyKindType, "Key");
            if (keyGetter == null)
            {
                Log.Error("[MPCompat_LfsAssign] PolicyKind.Key getter missing; policy filters were not installed.");
                return;
            }

            var harmony = new Harmony(HarmonyId);
            var postfix = new HarmonyMethod(typeof(Startup), nameof(Policies_Postfix));
            int patched = 0;

            foreach (string typeName in PolicyKindTypes)
            {
                Type nestedType = AccessTools.TypeByName(typeName);
                MethodInfo getter = nestedType != null ? AccessTools.PropertyGetter(nestedType, "Policies") : null;
                if (getter == null)
                {
                    Log.Warning("[MPCompat_LfsAssign] Missing Policies getter on " + typeName);
                    continue;
                }

                harmony.Patch(getter, postfix: postfix);
                patched++;
            }

            Log.Message($"[MPCompat_LfsAssign] Installed {patched} per-colony policy list filters.");
        }

        private static void Policies_Postfix(object __instance, ref IReadOnlyList<Policy> __result)
        {
            if (__instance == null || __result == null || !PolicyBridge.IsFilteringActive)
                return;

            var kind = keyGetter.Invoke(__instance, null) as string;
            if (string.IsNullOrEmpty(kind))
                return;

            __result = PolicyBridge.FilterPolicies(__result, kind);
        }
    }
}
