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

        private static MethodInfo policyGetter;
        private static readonly Dictionary<Type, string> keys = new();
        [ThreadStatic] private static Panel panel;
        [ThreadStatic] private static Dictionary<Type, DisplayPolicyCache> cachedLists;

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

            InstallLists(new Harmony(HarmonyId), policyKindType);
            Log.Message("[MPCompat_LfsAssign] Installed per-colony Assign and Manage Policies filters.");
        }

        // Patch only the five display reads. Undo/redo, uniqueness checks and
        // synchronisation still receive the original complete database.
        private static void InstallLists(Harmony harmony, Type kind)
        {
            Type View(string name) => kind.Assembly.GetType("UIRethemed.Assign." + name, true);
            policyGetter = AccessTools.PropertyGetter(kind, "Policies");
            foreach (var name in new[] { "Apparel", "Food", "Drug", "Reading" })
                keys[View("PolicyKind+" + name + "Kind")] = name.ToLowerInvariant();

            foreach (var (type, method) in new[] { ("AssignTable", "PolicyChoices"), ("PolicyPanel", "TrayHeight"),
                ("PolicyPanel", "KindTray"), ("PolicyWindow", "List"), ("PolicyWindow", "First") })
                harmony.Patch(AccessTools.DeclaredMethod(View(type), method),
                    transpiler: new HarmonyMethod(typeof(Startup), nameof(DisplayReads)));
            harmony.Patch(AccessTools.DeclaredMethod(View("PolicyPanel"), "Draw"),
                prefix: new HarmonyMethod(typeof(Startup), nameof(EnterPanel)),
                finalizer: new HarmonyMethod(typeof(Startup), nameof(LeavePanel)));
        }

        private static IEnumerable<CodeInstruction> DisplayReads(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var param = Array.FindIndex(original.GetParameters(), p => p.ParameterType == policyGetter.DeclaringType);
            int found = 0;
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (param < 0 || !instruction.Calls(policyGetter)) continue;
                yield return CodeInstruction.LoadArgument(param);
                yield return CodeInstruction.Call(typeof(Startup), nameof(Display));
                found++;
            }
            if (found != 1) Log.Warning("[MPCompat_LfsAssign] Unexpected policy reads in " + original.Name);
        }

        private sealed class Panel
        {
            internal readonly Dictionary<object, (IReadOnlyList<Policy> Source, int Count, int Colony,
                IReadOnlyList<Policy> Rows)> Lists = new();
        }

        private static void EnterPanel(out Panel __state)
        {
            __state = panel;
            panel = new Panel();
        }

        private static void LeavePanel(Panel __state) => panel = __state;

        private static IReadOnlyList<Policy> Display(IReadOnlyList<Policy> source, object kind)
        {
            if (source == null || kind == null || !keys.TryGetValue(kind.GetType(), out string key))
                return source;
            if (!PolicyBridge.IsFilteringActive)
            {
                cachedLists?.Clear();
                return source;
            }
            int colony = PolicyBridge.Acting;
            Policy currentDefault = PolicyBridge.CurrentDefault(key);
            if (PolicyBridge.TryGetDisplayState(out var state))
            {
                cachedLists ??= new Dictionary<Type, DisplayPolicyCache>();
                Type type = kind.GetType();
                if (cachedLists.TryGetValue(type, out var saved) && saved.Matches(source, colony, currentDefault, state))
                    return saved.Rows;
                var filtered = PolicyBridge.FilterDisplay(source, key, colony, currentDefault);
                cachedLists[type] = new DisplayPolicyCache(source, key, colony, currentDefault, state, filtered);
                return filtered;
            }
            cachedLists?.Clear();
            if (panel != null && panel.Lists.TryGetValue(kind, out var cached) &&
                ReferenceEquals(cached.Source, source) && cached.Count == source.Count && cached.Colony == colony)
                return cached.Rows;
            var rows = PolicyBridge.FilterDisplay(source, key, colony, currentDefault);
            if (panel != null) panel.Lists[kind] = (source, source.Count, colony, rows);
            return rows;
        }
    }
}
