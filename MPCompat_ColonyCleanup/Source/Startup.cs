using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ColonyCleanup;

[StaticConstructorOnStartup]
public static class Startup
{
    internal const string Id = "mpcompat.colonycleanup";
    private static readonly Guid Core64 = new("756c567e-e714-4b13-820a-276642c1c53f");

    static Startup()
    {
        if (!Multiplayer.Available) return;
        var core = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
            a.GetName().Name == "ColonyTogether.Prototype");
        if (core?.ManifestModule.ModuleVersionId != Core64 || Multiplayer.HostApiVersion != 12)
        {
            Log.Warning("[MPCompat_ColonyCleanup] Unreviewed ColonyTogether build. Cleanup disabled.");
            return;
        }

        // A change in one UI must not disable the independent feature.
        Install("diplomacy", harmony => Diplomacy.Install(harmony, core));
        Install("markers", harmony => MarkerCommand.Install(harmony, core));
    }

    private static void Install(string feature, Action<Harmony> install)
    {
        var harmony = new Harmony(Id + "." + feature);
        try
        {
            install(harmony);
            Log.Message($"[MPCompat_ColonyCleanup] Enabled {feature}.");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Error($"[MPCompat_ColonyCleanup] Disabled {feature}. {error}");
        }
    }
}
