using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsAnimals
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.animals";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Animals";

        private static readonly string[] LocalWindows =
        {
            "UIRethemed.Animals.AnimalsHelp",
            "UIRethemed.Animals.AutoSlaughterWindow",
            "UIRethemed.Animals.RenameWindow"
        };

        private static readonly string[] FoodPolicyTypes =
        {
            "UIRethemed.Animals.BatchChanges",
            "UIRethemed.Animals.AnimalsData",
            "UIRethemed.Animals.ColumnCells",
            "UIRethemed.Animals.DetailsPanel",
            "UIRethemed.Animals.AnimalTable",
            "UIRethemed.Animals.FoodColumn"
        };

        private static readonly MethodInfo AllFoodRestrictionsGetter =
            AccessTools.PropertyGetter(typeof(FoodRestrictionDatabase), nameof(FoodRestrictionDatabase.AllFoodRestrictions));

        private static readonly MethodInfo VisibleFoodPoliciesMethod =
            AccessTools.Method(typeof(Startup), nameof(VisibleFoodPolicies), new[] { typeof(FoodRestrictionDatabase) });

        private static int patchedCallSites;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            if (AccessTools.TypeByName("UIRethemed.Animals.BatchChanges") == null
                && AccessTools.TypeByName("UIRethemed.Animals.AnimalsData") == null)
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
                    Log.Warning($"[MPCompat_LfsAnimals] Failed to register {typeName} as local: {res}");
                }
            }

            PolicyBridge.Init();
            if (!PolicyBridge.HasBridge)
            {
                Log.Message("[MPCompat_LfsAnimals] Local windows installed (policy bridge unavailable).");
                return;
            }

            if (AllFoodRestrictionsGetter == null || VisibleFoodPoliciesMethod == null)
            {
                Log.Error("[MPCompat_LfsAnimals] Could not resolve FoodRestrictionDatabase.AllFoodRestrictions.");
                return;
            }

            var harmony = new Harmony(HarmonyId);
            var transpiler = new HarmonyMethod(typeof(Startup), nameof(ReplaceFoodPolicies_Transpiler));
            int patchedMethods = 0;

            foreach (string typeName in FoodPolicyTypes)
            {
                Type type = AccessTools.TypeByName(typeName);
                if (type == null)
                    continue;

                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (method == null || method.GetMethodBody() == null || !CallsAllFoodRestrictions(method))
                        continue;

                    harmony.Patch(method, transpiler: transpiler);
                    patchedMethods++;
                }
            }

            Log.Message($"[MPCompat_LfsAnimals] Local windows installed; patched {patchedMethods} methods ({patchedCallSites} AllFoodRestrictions call sites).");
        }

        public static List<FoodPolicy> VisibleFoodPolicies(FoodRestrictionDatabase db)
        {
            if (db == null)
                return new List<FoodPolicy>();

            List<FoodPolicy> all = db.AllFoodRestrictions;
            return PolicyBridge.IsFilteringActive
                ? PolicyBridge.FilterPolicies(all, "food")
                : all;
        }

        private static bool CallsAllFoodRestrictions(MethodBase method)
        {
            try
            {
                foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(method))
                {
                    if ((ins.Key == OpCodes.Call || ins.Key == OpCodes.Callvirt)
                        && MPCompat.Shared.LfsPolicyLists.IsFoodSource(ins.Value, AllFoodRestrictionsGetter))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static IEnumerable<CodeInstruction> ReplaceFoodPolicies_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && MPCompat.Shared.LfsPolicyLists.IsFoodSource(ins.operand, AllFoodRestrictionsGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = VisibleFoodPoliciesMethod;
                    patchedCallSites++;
                }
                yield return ins;
            }
        }
    }
}
