using System;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

[StaticConstructorOnStartup]
public static class Startup
{
    internal const string Id = "mpcompat.vehicleinteriorframework";
    internal static bool Ready { get; private set; }

    static Startup()
    {
        if (!Multiplayer.Available) return;
        var harmony = new Harmony(Id);
        try
        {
            if (Multiplayer.HostApiVersion != 12 ||
                Bridge.Assembly("ColonyTogether.Prototype").ManifestModule.ModuleVersionId != new Guid("756c567e-e714-4b13-820a-276642c1c53f") ||
                Bridge.Assembly("VehicleInteriorFramework").ManifestModule.ModuleVersionId != new Guid("7a3d2941-11d4-4744-af56-991fbbdb5e0a") ||
                Bridge.Assembly("Vehicles").ManifestModule.ModuleVersionId != new Guid("016f1654-e269-4bee-b544-e6a5037db5e8"))
                throw new NotSupportedException("Unreviewed Multiplayer, Vehicle Framework or Vehicle Interior Framework build.");
            Retrofit.Install(harmony);
            CargoBox.Install(harmony);
            CargoUnload.Install();
            CabinEntry.Install(harmony);
            TransitPaths.Install(harmony);
            harmony.Patch(AccessTools.DeclaredMethod(Bridge.Vif("RVwithPD.RemoteBox.RemoteBox_Building"),
                "Notify_SettingsChanged", Type.EmptyTypes), prefix: new HarmonyMethod(typeof(Startup), nameof(IsHaulSource)));
            CargoPlacement.Install(harmony);
            Payload.Install(harmony);
            CargoRoutes.Install(harmony);
            Ownership.Install(harmony);
            Travel.Install(harmony);
            CaravanBridge.Install(harmony);
            KeepCargo.Install(harmony);
            Bridge.Require(Multiplayer.RegisterCompatibilityFor(typeof(Startup), "Chaotic.RVInterior"), "VIF compatibility");
            Ready = true;
            Log.Message("[MPCompat_VehicleInteriorFramework] Host retrofit, ownership, caravan and travel hooks ready.");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Id);
            Log.Error("[MPCompat_VehicleInteriorFramework] Multiplayer protection unavailable. Do not load a campaign. " + error);
        }
    }

    // CT refreshes storage settings on the cab seat. The pinned VIF callback only
    // notifies the haulables lister and unconditionally casts the seat to IHaulSource.
    private static bool IsHaulSource(Thing __instance) => __instance is IHaulSource;
}
