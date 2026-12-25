using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsIdeology
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.ideology";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Ideology";

        private static readonly MethodInfo FindMapsGetter =
            AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps));

        private static readonly MethodInfo OwnOrNeutralMapsMethod =
            AccessTools.Method(typeof(Startup), nameof(OwnOrNeutralMaps), Type.EmptyTypes);

        private static int patchedCallSites;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type ideoDataType = AccessTools.TypeByName("UIRethemed.Ideology.IdeoData");
            if (ideoDataType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            Type gridPickerType = AccessTools.TypeByName("UIRethemed.Ideology.GridPicker");
            if (gridPickerType != null && !gridPickerType.IsAbstract && typeof(Window).IsAssignableFrom(gridPickerType))
            {
                string res = Multiplayer.RegisterWindowRule(gridPickerType, "local");
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning("[MPCompat_LfsIdeology] Failed to register GridPicker as local: " + res);
                }
            }

            if (FindMapsGetter == null || OwnOrNeutralMapsMethod == null)
            {
                Log.Error("[MPCompat_LfsIdeology] Could not resolve Find.Maps getter; hooks were not installed.");
                return;
            }

            var harmony = new Harmony(HarmonyId);
            var transpiler = new HarmonyMethod(typeof(Startup), nameof(ReplaceFindMaps_Transpiler));
            int patchedMethods = 0;

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(ideoDataType))
            {
                if (method == null || method.GetMethodBody() == null || !CallsFindMaps(method))
                    continue;

                harmony.Patch(method, transpiler: transpiler);
                patchedMethods++;
            }

            Log.Message($"[MPCompat_LfsIdeology] Patched {patchedMethods} methods ({patchedCallSites} Find.Maps call sites).");
        }

        public static List<Map> OwnOrNeutralMaps()
        {
            List<Map> all = Find.Maps;
            if (!Multiplayer.InSession || all == null)
                return all;

            Faction own = Faction.OfPlayerSilentFail;
            if (own == null)
                return all;

            return all
                .Where(m => m != null && (m.ParentFaction == null || !m.ParentFaction.IsPlayer || m.ParentFaction == own))
                .ToList();
        }

        private static bool CallsFindMaps(MethodBase method)
        {
            try
            {
                foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(method))
                {
                    if ((ins.Key == OpCodes.Call || ins.Key == OpCodes.Callvirt)
                        && Equals(ins.Value, FindMapsGetter))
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

        private static IEnumerable<CodeInstruction> ReplaceFindMaps_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && Equals(ins.operand, FindMapsGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = OwnOrNeutralMapsMethod;
                    patchedCallSites++;
                }
                yield return ins;
            }
        }
    }
}
