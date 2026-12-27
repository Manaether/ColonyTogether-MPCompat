using System;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_DeadManSwitch
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.deadmanswitch";

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 6)
                return;

            Type dmsType = AccessTools.TypeByName("DMS.TransportersArrivalAction_LifterLanding");
            Type exosuitType = AccessTools.TypeByName("Exosuit.CompExosuitDrone");
            Type fortifiedType = AccessTools.TypeByName("Fortified.CompPaintable");
            Type dmseType = AccessTools.TypeByName("DMSE.GameComponent_ImpactTimeline");
            Type dmseVgeType = AccessTools.TypeByName("DMSE.VGE.PointDefenceCompat");
            Type ancientCorpsType = AccessTools.TypeByName("AncientCorps.AncientCorpsUltility")
                ?? AccessTools.TypeByName("AncientCorps.GameComponent_DefconLevel")
                ?? AccessTools.TypeByName("DMSAC.GameComponent_DefconLevel");

            if (dmsType == null && exosuitType == null && fortifiedType == null
                && dmseType == null && dmseVgeType == null && ancientCorpsType == null)
            {
                return;
            }

            RegisterTargets(dmsType, exosuitType, fortifiedType, dmseType, ancientCorpsType);

            var harmony = new Harmony(HarmonyId);
            string syncSummary = SyncMethodBridge.Install(harmony, exosuitType?.Assembly, fortifiedType?.Assembly);
            string lifterSummary = LifterAndPermitSync.Install(harmony, dmsType != null, exosuitType != null);
            string dmsSummary = DmsGameplaySync.Install(harmony, dmsType != null);
            string fffExoSummary = FortifiedAndExosuitSync.Install(harmony, exosuitType != null, fortifiedType != null);
            string dmseAncientSummary = DmseAndAncientCorpsSync.Install(harmony, dmseType != null, dmseVgeType != null, ancientCorpsType != null);
            string localSummary = LocalStateAndMultiColony.Install(harmony);

            Log.Message($"[MPCompat_DeadManSwitch] Installed ({syncSummary}; {lifterSummary}; {dmsSummary}; {fffExoSummary}; {dmseAncientSummary}; {localSummary}).");
        }

        private static void RegisterTargets(
            Type dmsType,
            Type exosuitType,
            Type fortifiedType,
            Type dmseType,
            Type ancientCorpsType)
        {
            if (dmsType != null)
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "Aoba.DeadManSwitch.Core");
            if (exosuitType != null)
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "Aoba.Exosuit.Framework");
            if (fortifiedType != null)
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "AOBA.Framework");
            if (dmseType != null)
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "Aoba.DeadManSwitch.Expedition");
            if (ancientCorpsType != null)
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "Aoba.DeadManSwitch.AncientCorps");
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
