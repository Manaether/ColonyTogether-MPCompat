using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_Spirits;

[StaticConstructorOnStartup]
public static class Startup
{
    static Startup()
    {
        if (!Multiplayer.Available) return;
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var red = assemblies.FirstOrDefault(a => a.GetName().Name == "REDSpirit");
        if (red == null) return;
        var ct = assemblies.FirstOrDefault(a => a.GetName().Name == "ColonyTogether.Prototype");
        if (Multiplayer.HostApiVersion != 12 || ct?.ManifestModule.ModuleVersionId !=
            new Guid("756c567e-e714-4b13-820a-276642c1c53f"))
        {
            Log.Warning("[MPCompat_Spirits] Unreviewed multiplayer build. Recovery disabled.");
            return;
        }
        var h = new Harmony("mpcompat.spirits");
        try
        {
            Bridge.Install(red,ct,h);
            Log.Message("[MPCompat_Spirits] Installed host death and colony return hooks.");
        }
        catch(Exception ex)
        {
            h.UnpatchAll(h.Id);
            Log.Error("[MPCompat_Spirits] Incompatible Spirits hooks. Recovery disabled. " + ex);
            return;
        }
        try { Tracker.Install(ct); }
        catch(Exception ex)
        {
            Log.Error("[MPCompat_Spirits] Quest tracking unavailable. " + ex);
        }
    }
}
