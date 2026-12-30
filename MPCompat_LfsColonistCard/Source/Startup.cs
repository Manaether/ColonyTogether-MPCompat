using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsColonistCard
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.colonistcard";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.ColonistCard";

        private static MethodInfo policyOfMethod;
        [ThreadStatic] private static Pawn policyPawn;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type pawnPoliciesType = AccessTools.TypeByName("UIRethemed.ColonistCard.PawnPolicies");
            if (pawnPoliciesType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            PolicyBridge.Init();
            if (!PolicyBridge.HasBridge)
            {
                Log.Warning("[MPCompat_LfsColonistCard] ColonyTogether policy bridge unavailable; policy filter was not installed.");
                return;
            }

            MethodInfo allMethod = AccessTools.Method(pawnPoliciesType, "All", new[] { typeof(string) });
            policyOfMethod = AccessTools.Method(pawnPoliciesType, "Of", new[] { typeof(Pawn), typeof(string) });

            if (allMethod == null)
            {
                Log.Error("[MPCompat_LfsColonistCard] PawnPolicies.All(string) missing; policy filter was not installed.");
                return;
            }

            var harmony = new Harmony(HarmonyId);
            // The inspected pawn can differ from the map selection.
            Type menu = AccessTools.TypeByName("UIRethemed.ColonistCard.PolicyMenu");
            MethodInfo sections = menu == null ? null : AccessTools.DeclaredMethod(menu, "Sections", new[] { typeof(Pawn), typeof(string) });
            if (sections != null)
                harmony.Patch(sections,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(Sections_Prefix)),
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(Sections_Finalizer)));
            var care = AccessTools.TypeByName("UIRethemed.ColonistCard.CareButtons");
            var food = care == null ? null : AccessTools.DeclaredMethod(care, "FoodOptions", new[] { typeof(Pawn) });
            if (food != null)
                harmony.Patch(food, transpiler: new HarmonyMethod(typeof(Startup), nameof(CareFood)));
            harmony.Patch(allMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(All_Postfix)));
            Log.Message("[MPCompat_LfsColonistCard] Per-colony PawnPolicies filter installed.");
        }

        private static IEnumerable<CodeInstruction> CareFood(IEnumerable<CodeInstruction> instructions)
        {
            var getter = AccessTools.PropertyGetter(typeof(FoodRestrictionDatabase), nameof(FoodRestrictionDatabase.AllFoodRestrictions));
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (!MPCompat.Shared.LfsPolicyLists.IsFoodSource(instruction.operand, getter)) continue;
                yield return CodeInstruction.LoadArgument(0);
                yield return CodeInstruction.Call(typeof(Startup), nameof(VisibleFoodPolicies));
            }
        }

        private static List<FoodPolicy> VisibleFoodPolicies(List<FoodPolicy> source, Pawn pawn) =>
            PolicyBridge.IsFilteringActive
                ? PolicyBridge.FilterPolicies(source, "food", pawn, pawn?.foodRestriction?.CurrentFoodPolicy)
                : source;

        private static void Sections_Prefix(Pawn __0, out Pawn __state)
        {
            __state = policyPawn;
            policyPawn = __0;
        }

        private static void Sections_Finalizer(Pawn __state)
        {
            policyPawn = __state;
        }

        private static string MapPartToKind(string part)
        {
            switch (part)
            {
                case "Apparel": return "apparel";
                case "Food": return "food";
                case "Drugs": return "drug";
                case "Reading": return "reading";
                default: return null;
            }
        }

        private static void All_Postfix(string part, ref IEnumerable<Policy> __result)
        {
            if (__result == null || !PolicyBridge.IsFilteringActive)
                return;

            string kind = MapPartToKind(part);
            if (kind == null)
                return;

            Pawn selected = policyPawn ?? Find.Selector?.SingleSelectedThing as Pawn;
            Policy current = (selected != null && policyOfMethod != null)
                ? policyOfMethod.Invoke(null, new object[] { selected, part }) as Policy
                : null;

            __result = PolicyBridge.FilterPolicies(__result, kind, selected, current);
        }
    }
}
