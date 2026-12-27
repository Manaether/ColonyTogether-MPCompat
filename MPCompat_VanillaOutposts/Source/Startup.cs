using System;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VanillaOutposts
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.vanillaoutposts";

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 7)
                return;

            Type outpostType = AccessTools.TypeByName("Outposts.Outpost");
            if (outpostType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), "VanillaExpanded.Outposts");
            if (AccessTools.TypeByName("VOEAdditionalOutposts.Outpost_ChooseResultFloat") != null)
            {
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "MrHydralisk.VOEAdditionalOutposts");
            }

            var harmony = new Harmony(HarmonyId);
            string exposeSummary = ExposeDataFix.Install(harmony, outpostType);
            string createSummary = CreateCampSync.Install(harmony, outpostType);

            Log.Message($"[MPCompat_VanillaOutposts] Installed ({exposeSummary}; {createSummary}).");
        }

        internal static bool IsSpectator(int player)
        {
            MpPlayer info = Multiplayer.Player(player);
            return info != null && info.IsSpectator;
        }
    }
}
