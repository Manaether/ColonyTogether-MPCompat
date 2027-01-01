using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

public sealed partial class CargoBox
{
    private static FieldInfo queuedCargo;

    private static void InstallAutoAllow(Harmony h)
    {
        var vehicle = Bridge.Vf("Vehicles.VehiclePawn");
        queuedCargo = AccessTools.DeclaredField(vehicle, "cargoToLoad");
        if (queuedCargo?.FieldType != typeof(List<TransferableOneWay>))
            throw new System.MissingFieldException("Vehicle cargo order");
        // Both VF Accept and CT's validated host replay assign cargoToLoad
        // before they register the hauling order. A cancelled dialog never does.
        h.Patch(AccessTools.DeclaredMethod(Bridge.Vf("Vehicles.VehicleReservationManager"),
            "RegisterLister", new[] { vehicle, typeof(string) }),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(LoadOrdered)));
        h.Patch(AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan"), "Track"),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(Packed)));
    }

    internal static IEnumerable<ThingDef> SelectedTypes(IEnumerable<(ThingDef def, int count)> rows) =>
        rows.Where(r => r.count > 0 && r.def?.category == ThingCategory.Item)
            .Select(r => r.def).Distinct();

    private static void LoadOrdered(Pawn __0, string __1)
    {
        if (__1 != "LoadVehicle" || !Startup.Ready || !Bridge.Host ||
            Scribe.mode != LoadSaveMode.Inactive || !__0.Spawned ||
            queuedCargo.GetValue(__0) is not List<TransferableOneWay> { Count: > 0 } rows) return;
        var box = Receiver(__0);
        if (box == null) return;
        foreach (var type in SelectedTypes(rows.Where(r => r?.things?.Count > 0)
                     .Select(r => (r.AnyThing?.def, r.CountToTransfer))))
            box.Enable(type);
    }

    // VIF caravan jobs bypass the Load Cargo lister and track the physical
    // stack after delivery. Only the receiving vehicle gets this permission.
    private static void Packed(Thing __1)
    {
        if (!Startup.Ready || !Bridge.Host || __1?.ParentHolder is not Pawn_InventoryTracker holder ||
            !Eligible(__1) || holder.pawn?.inventory != holder) return;
        Receiver(holder.pawn)?.Enable(__1.def);
    }

    private static CargoBox Receiver(Pawn vehicle)
    {
        if (vehicle?.Faction?.def?.isPlayer != true || Bridge.Interior(vehicle) is not { } interior ||
            Bridge.Vehicle(interior) != vehicle || !Open(vehicle, interior)) return null;
        return Boxes(interior).FirstOrDefault(b => b.Faction == vehicle.Faction);
    }

    private void Enable(ThingDef type)
    {
        var filter = GetStoreSettings()?.filter;
        if (filter == null || type?.category != ThingCategory.Item || filter.Allows(type) ||
            !GetParentStoreSettings().AllowedToAccept(type)) return;
        filter.SetAllow(type, true);
        MarkDirty(this);
    }
}
