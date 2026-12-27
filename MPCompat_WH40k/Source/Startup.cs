using System;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WH40k
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.wh40k";
        private const string TargetPackageId = "emitbreaker.MIM.WH40k.Core";

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 6)
                return;

            if (AccessTools.TypeByName("MIM40kFactions.GameComponent_AssaultPodDrops") == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            var harmony = new Harmony(HarmonyId);
            string pods = AssaultPodAndAircraftSync.Install(harmony);
            string crew = VehicleCrewSync.Install(harmony);
            string dialogs = DialogsAndWorkbenchSync.Install(harmony);
            string local = LocalVisualState.Install();

            Log.Message($"[MPCompat_WH40k] Installed ({pods}; {crew}; {dialogs}; {local}).");
        }

        internal static bool IsRefused(string result)
        {
            return !string.IsNullOrEmpty(result) && result.StartsWith("refused|", StringComparison.Ordinal);
        }

        internal static bool IsSpectator(int player)
        {
            MpPlayer info = Multiplayer.Player(player);
            return info != null && info.IsSpectator;
        }
    }
}
