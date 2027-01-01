using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

// Both exterior tabs resolve the same shelf. No second filter or virtual stockpile.
internal static class CargoStorageTab
{
    internal static CargoBox Shelf(Thing selected)
    {
        if (selected is not Pawn { Spawned: true } vehicle || !Vehicle.IsInstanceOfType(vehicle) ||
            !Bridge.Active ||
            vehicle.Faction != Faction.OfPlayer || Bridge.Interior(vehicle) is not { } interior ||
            Bridge.Vehicle(interior) != vehicle || !CargoBox.Open(vehicle, interior)) return null;
        return CargoBox.Boxes(interior).FirstOrDefault(b => b.Faction == vehicle.Faction);
    }

    private static readonly System.Type Vehicle = Bridge.Vf("Vehicles.VehiclePawn");
    internal static void Install(Harmony h)
    {
        h.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.GetInspectTabs)),
            postfix: new HarmonyMethod(typeof(CargoStorageTab), nameof(Tabs)));
        // Use the shelf's real ITab_Storage. Stack gap deliberately ignores subclasses
        // from mod assemblies. Resolve the linked box only when vanilla found no store.
        h.Patch(AccessTools.DeclaredMethod(typeof(ITab_Storage), "GetThingOrThingCompStoreSettingsParent"),
            postfix: new HarmonyMethod(typeof(CargoStorageTab), nameof(StorageOwner)));
        VehicleContents.Install(h);
        StackGap.Install(h);
        // CT uses TabStore for both the selected thing's snapshot and the
        // host edit after OwnedThing validation. Preserve any native provider.
        h.Patch(AccessTools.Method(Bridge.Ct("AllyStorageSettings"), "TabStore"),
            postfix: new HarmonyMethod(typeof(CargoStorageTab), nameof(StorageOwner)));
    }

    private static void Tabs(Thing __instance, ref IEnumerable<InspectTabBase> __result)
    {
        if (!Vehicle.IsInstanceOfType(__instance) || Shelf(__instance) == null) return;
        var tabs = (__result ?? Enumerable.Empty<InspectTabBase>()).ToList();
        if (!tabs.Any(t => t is ITab_Storage))
            tabs.Add(InspectTabManager.GetSharedInstance(typeof(ITab_Storage)));
        if (!tabs.Any(t => t is AdaptiveStorage.ContentsITab))
            tabs.Add(VehicleContents.Tab);
        __result = tabs;
    }

    private static void StorageOwner(Thing __0, ref IStoreSettingsParent __result)
    {
        if (__result == null && Vehicle.IsInstanceOfType(__0)) __result = Shelf(__0);
    }
}
