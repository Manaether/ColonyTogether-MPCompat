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
            harmony.Patch(allMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(All_Postfix)));
            Log.Message("[MPCompat_LfsColonistCard] Per-colony PawnPolicies filter installed.");
        }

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
