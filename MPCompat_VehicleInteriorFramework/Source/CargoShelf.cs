using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

namespace MPCompat_VehicleInteriorFramework;

public sealed partial class CargoBox
{
    // ASF indexes the actual items on one cell. Vanilla multiplies the number
    // of free slots by stackLimit, so never pass int.MaxValue to that operation.
    internal static int GridSlots(int occupied) => occupied < int.MaxValue ? occupied + 1 : occupied;
    public override int MaxItemsInCell => GridSlots(StoredThings?.CellWiseCount ?? 0);

    public override bool AllowItemForbiddingAccess => !Bridge.Active && base.AllowItemForbiddingAccess;

    private static void InstallShelf(Harmony h)
    {
        CargoStorageTab.Install(h);
        InstallAutoAllow(h);
        h.Patch(AccessTools.Method(typeof(AdaptiveStorage.Strings), "Stacks"),
            prefix: new HarmonyMethod(typeof(CargoBox), nameof(StackLabel)));
        h.Patch(AccessTools.Method(typeof(StoreUtility), nameof(StoreUtility.IsGoodStoreCell)),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(CheckCell)));
        h.Patch(AccessTools.Method(typeof(HaulAIUtility), nameof(HaulAIUtility.HaulToCellStorageJob)),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(LimitHaul)));
        foreach (var method in AccessTools.GetDeclaredMethods(typeof(Pawn_CarryTracker))
            .Where(m => m.Name == nameof(Pawn_CarryTracker.TryDropCarriedThing)))
            h.Patch(method, prefix: new HarmonyMethod(typeof(CargoBox),
                method.GetParameters()[1].ParameterType == typeof(int) ? nameof(DropPart) : nameof(DropStack)));
        h.Patch(AccessTools.PropertyGetter(typeof(AdaptiveStorage.ContentsITab), "SlotLimit"),
            prefix: new HarmonyMethod(typeof(CargoBox), nameof(ShowWeightCapacity)));
        h.Patch(AccessTools.PropertyGetter(typeof(AdaptiveStorage.ContentsITab), "CanRemoveThings"),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(UseHostTransfers)));
        h.Patch(AccessTools.PropertyGetter(typeof(AdaptiveStorage.ContentsITab), "DisplaySlider"),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(HideStackSlider)));
        h.Patch(AccessTools.Method(typeof(AdaptiveStorage.ThingClass), "HasCapacityForThing"),
            postfix: new HarmonyMethod(typeof(CargoBox), nameof(StorageCapacity)));
    }

    // ASF sums the selected slot limits. Multiple unbounded shelves would
    // overflow that sum. Show the actual stack count without a denominator.
    private static bool ShowWeightCapacity(AdaptiveStorage.ContentsITab __instance, ref int __result)
    {
        if (!VehicleContents.IsExterior(__instance) && !__instance.SelectedStorages.Any(s => s is CargoBox)) return true;
        __result = int.MaxValue;
        return false;
    }

    // The exterior tab routes drops to the host. On the interior shelf keep
    // using the authenticated Cargo box command instead of ASF's local eject.
    private static void UseHostTransfers(AdaptiveStorage.ContentsITab __instance, ref bool __result)
    {
        if (__result && !VehicleContents.IsExterior(__instance) && __instance.SelectedStorages.Any(s => s is CargoBox) && Bridge.Active) __result = false;
    }

    private static void HideStackSlider(AdaptiveStorage.ContentsITab __instance, ref bool __result)
    {
        if (__result && __instance.SelectedStorages.Any(s => s is CargoBox)) __result = false;
    }

    private static bool StackLabel(int __0, int __1, ref string __result)
    {
        if (__1 != int.MaxValue) return true;
        __result = Text($"{__0} stacks", $"{__0} piles");
        return false;
    }

    private static CargoBox At(Map map, IntVec3 cell) =>
        map is { IsPocketMap: true, Disposed: false } && cell.InBounds(map) ? cell.GetEdifice(map) as CargoBox : null;

    // VIF asks IsGoodStoreCell across connected maps. ASF also has its own
    // faster capacity query. Both must see the same shelf, even for an item
    // outside. Current storage stays valid if an upgrade is removed.
    private static void CheckCell(IntVec3 __0, Map __1, Thing __2, ref bool __result)
    {
        if (__result && At(__1, __0) is { } box && Bridge.Active)
            __result = box.Room(__2, 1) > 0;
    }

    private static void StorageCapacity(AdaptiveStorage.ThingClass __instance, Thing __0, ref bool __result)
    {
        if (__result && __instance is CargoBox { Spawned: true } box && Bridge.Active)
            __result = box.Room(__0, 1) > 0;
    }

    private static void LimitHaul(Pawn __0, Thing __1, IntVec3 __2, ref Job __result)
    {
        if (__result == null || At(__0.Map, __2) is not { } box || !Bridge.Active) return;
        __result = WithRoom(__result, box.Room(__1, __result.count));
    }

    // Capacity or ownership may have changed since the destination scan.
    // StartCarryThing silently changes a zero-count job into a one-item haul.
    internal static Job WithRoom(Job job, int room)
    {
        if (room <= 0 || job.count <= 0) return null;
        job.count = Math.Min(job.count, room);
        job.haulOpportunisticDuplicates = false;
        return job;
    }

    private static bool DropStack(Pawn_CarryTracker __instance, IntVec3 dropLoc, ThingPlaceMode mode) =>
        DropPart(__instance, dropLoc, __instance.CarriedThing?.stackCount ?? 0, mode);

    private static bool DropPart(Pawn_CarryTracker __instance, IntVec3 dropLoc, int count, ThingPlaceMode mode)
    {
        if (mode != ThingPlaceMode.Direct || At(__instance.pawn.MapHeld, dropLoc) is not { } box ||
            __instance.CarriedThing is not { } item || item is Pawn || !Bridge.Active) return true;
        return Bridge.Host && box.Faction == __instance.pawn.Faction && box.SettingsAllow(item) &&
            count > 0 && box.Room(item, count, true) == count;
    }

    private int weighTick = -1;
    private float usedAtTick, capacityAtTick;
    private int ownerAtTick;
    private bool parkedAtTick;

    internal static int ShelfCount(float capacity, float used, float mass, int requested, bool counted) =>
        Payload.Allow(capacity, used, 0, counted ? 0f : mass, requested);
    private int Room(Thing item, int requested, bool delivery = false)
    {
        if (item == null || requested <= 0 || item.Destroyed || item.def.category != ThingCategory.Item) return 0;
        if (item.Spawned && item.Map == Map && item.Position == Position) return requested;
        if (LiveVehicle() is not { } vehicle || vehicle.Faction != Faction ||
            item.Faction != null && item.Faction != Faction) return 0;
        var source = item.MapHeld;
        if (source != Map && (!vehicle.Spawned || source != vehicle.Map)) return 0;
        int now = Find.TickManager.TicksGame;
        if (delivery || weighTick != now)
        {
            usedAtTick = Payload.Used(vehicle);
            capacityAtTick = Payload.Capacity(vehicle);
            ownerAtTick = Bridge.Colony(Faction);
            parkedAtTick = vehicle.Spawned && Retrofit.Stationary(vehicle);
            weighTick = delivery ? -1 : now;
        }
        if (source != Map && !parkedAtTick) return 0;
        if (!AllowedOwner(Multiplayer.ThingColony(item), ownerAtTick, itemsShared.GetValue(null) is true)) return 0;
        // Spawned cabin goods are already in VIF's list. A carried stack
        // is absent from that list until the pawn actually drops it.
        bool counted = source == Map && (item.Spawned || item.ParentHolder is Pawn_InventoryTracker);
        return ShelfCount(capacityAtTick, usedAtTick, counted ? 0f : item.GetStatValue(StatDefOf.Mass), requested, counted);
    }

    private bool legacyBox;
    private bool seedInventory;
    public override void PostMake()
    {
        base.PostMake();
        seedInventory = true;
    }

    public override void ExposeData()
    {
        // ASF supplies a blank settings object when the old box has no XML
        // node. Detect that first, preserving intentional empty filters.
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            legacyBox = Scribe.loader.curXmlParent?["settings"] == null;
        base.ExposeData();
        if (Scribe.mode == LoadSaveMode.LoadingVars && legacyBox) seedInventory = true;
        else Scribe_Values.Look(ref seedInventory, "aeSeedCargoFilter", false);
        if (Scribe.mode == LoadSaveMode.PostLoadInit && (legacyBox || settings == null))
        {
            DefaultFilter();
            legacyBox = false;
        }
    }

    private void DefaultFilter()
    {
        settings = new StorageSettings(this);
        settings.CopyFrom(def.building.defaultStorageSettings);
    }

    public override string GetInspectString()
    {
        if (!Bridge.Active || LiveVehicle() is not { } vehicle) return base.GetInspectString();
        float used = Payload.Used(vehicle), capacity = Payload.Capacity(vehicle);
        return Text($"Vehicle load: {used:0.##} / {capacity:0.##} kg",
            $"Charge du véhicule : {used:0.##} / {capacity:0.##} kg");
    }

    public override void TickRare()
    {
        base.TickRare();
        if (!Startup.Ready || !Bridge.Host || !Spawned || Scribe.mode != LoadSaveMode.Inactive ||
            Current.ProgramState != ProgramState.Playing || LiveVehicle() is not { } vehicle ||
            vehicle.Faction != Faction || Faction?.def?.isPlayer != true ||
            vehicle.inventory?.innerContainer is not { } inventory || (!seedInventory && inventory.Count == 0) ||
            (vehicle.Spawned && Packing(vehicle))) return;

        using var scope = Multiplayer.ColonyScope(vehicle.Faction);
        if (vehicle.Faction != Faction.OfPlayer) return;
        int colony = Bridge.Colony(vehicle.Faction);
        if (seedInventory)
        {
            foreach (var stack in inventory.Where(Eligible).ToArray())
                if (AllowedOwner(Multiplayer.ThingColony(stack), colony, itemsShared.GetValue(null) is true)
                    && (stack.Faction == null || stack.Faction == vehicle.Faction)) Enable(stack.def);
            seedInventory = false;
        }
        // Keep VF's own hauling, packing ledger and save format. Once delivered,
        // move the real stack to the shelf. VIF already counts both locations.
        foreach (var stack in inventory.ToArray())
        {
            if (!Eligible(stack) || stack.holdingOwner != inventory || stack.Spawned ||
                stack.Faction != null && stack.Faction != vehicle.Faction ||
                !AllowedOwner(Multiplayer.ThingColony(stack), colony, itemsShared.GetValue(null) is true) ||
                !SettingsAllow(stack)) continue;
            int amount = StackGap.Fits(this, stack);
            if (amount <= 0) continue;
            bool moved = amount == stack.stackCount
                ? inventory.TryDrop(stack, Position, Map, ThingPlaceMode.Direct, out var item, playDropSound: false)
                : inventory.TryDrop(stack, Position, Map, ThingPlaceMode.Direct, amount, out item);
            if (moved) MarkDirty(vehicle, this, item);
        }
    }
}
