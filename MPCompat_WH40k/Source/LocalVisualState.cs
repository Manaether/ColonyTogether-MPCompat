using System;
using HarmonyLib;
using RimworldMultiplayer.Api;

namespace MPCompat_WH40k
{
    internal static class LocalVisualState
    {
        private static readonly string[] LocalComponentNames =
        {
            "MIM40kFactions.MapComponent_HediffGlow",
            "MIM40kFactions.GameComponent_PaintedTurretMaterials",
            "MIM40kFactions.Necron.MapComponent_MatrixTransportEffects",
            "MIM40kFactions.Orks.GameComponent_MapPawnCountCache"
        };

        public static string Install()
        {
            int registered = 0;
            for (int i = 0; i < LocalComponentNames.Length; i++)
            {
                Type type = AccessTools.TypeByName(LocalComponentNames[i]);
                if (type == null)
                    continue;

                string result = Multiplayer.RegisterLocalComponent(type);
                if (!Startup.IsRefused(result))
                    registered++;
            }

            return $"localVisualComps={registered}";
        }
    }
}
