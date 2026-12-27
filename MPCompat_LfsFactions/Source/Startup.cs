using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsFactions
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.factions";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Factions";

        private static readonly MethodInfo FactionIsPlayerGetter = AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.IsPlayer));
        private static readonly MethodInfo IsOwnColonyMethod = AccessTools.Method(typeof(Startup), nameof(IsOwnColony), new[] { typeof(Faction) });

        private static int patchedCallSites;

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            Type factionDataType = AccessTools.TypeByName("UIRethemed.Factions.FactionData");
            Type factionListType = AccessTools.TypeByName("UIRethemed.Factions.FactionList");
            Type factionsTabType = AccessTools.TypeByName("UIRethemed.Factions.FactionsTab");
            Type factionCentreType = AccessTools.TypeByName("UIRethemed.Factions.FactionCentre");
            if (factionCentreType == null && factionDataType == null && factionListType == null && factionsTabType == null)
                return;

            if (FactionIsPlayerGetter == null || IsOwnColonyMethod == null)
            {
                Log.Error("[MPCompat_LfsFactions] Could not resolve Faction.IsPlayer getter; hooks were not installed.");
                return;
            }

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            var harmony = new Harmony(HarmonyId);
            var transpiler = new HarmonyMethod(typeof(Startup), nameof(ReplaceIsPlayer_Transpiler));
            int patchedMethods = 0;

            foreach (Type type in new[] { factionDataType, factionListType, factionsTabType, factionCentreType })
            {
                if (type == null)
                    continue;

                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                {
                    if (method == null || method.GetMethodBody() == null)
                        continue;

                    if (type == factionCentreType && method.Name != "BuildRelations")
                        continue;

                    if (!CallsIsPlayer(method))
                        continue;

                    harmony.Patch(method, transpiler: transpiler);
                    patchedMethods++;
                }
            }

            Log.Message($"[MPCompat_LfsFactions] Patched {patchedMethods} methods ({patchedCallSites} Faction.IsPlayer call sites).");
        }

        public static bool IsOwnColony(Faction faction)
        {
            if (faction == null)
                return false;

            if (!Multiplayer.InSession)
                return faction.IsPlayer;

            Faction own = Faction.OfPlayerSilentFail;
            return own != null ? faction == own : faction.IsPlayer;
        }

        private static bool CallsIsPlayer(MethodBase method)
        {
            try
            {
                foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(method))
                {
                    if ((ins.Key == OpCodes.Call || ins.Key == OpCodes.Callvirt)
                        && Equals(ins.Value, FactionIsPlayerGetter))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Skip methods whose IL body cannot be read cleanly.
            }

            return false;
        }

        private static IEnumerable<CodeInstruction> ReplaceIsPlayer_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && Equals(ins.operand, FactionIsPlayerGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = IsOwnColonyMethod;
                    patchedCallSites++;
                }
                yield return ins;
            }
        }
    }
}
