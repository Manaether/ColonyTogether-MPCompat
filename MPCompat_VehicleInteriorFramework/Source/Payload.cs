using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace MPCompat_VehicleInteriorFramework;

internal static class Payload
{
    private static readonly Type Vehicle = Bridge.Vf("Vehicles.VehiclePawn");
    private static readonly FieldInfo Cargo = AccessTools.DeclaredField(Bridge.Vf("Vehicles.VehicleStatDefOf"), "CargoCapacity");
    private static readonly MethodInfo Stat = AccessTools.DeclaredMethod(Vehicle, "GetStatValue", new[] { Cargo.FieldType });
    private static readonly MethodInfo Items = AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.InteriorCargo"), "Items");
    private static readonly MethodInfo Selected = AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.InteriorCargo"), "SelectedVehicle");
    private static readonly PropertyInfo Aboard = AccessTools.Property(Vehicle, "AllPawnsAboard");
    private static readonly Type Plan = Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan");
    private static readonly MethodInfo Hauls = AccessTools.DeclaredMethod(Plan, "PackingHauls");
    private static readonly Type Context = Bridge.Vif("VehicleInteriorFramework.ConnectedMaps.JobMapContext");
    private static readonly MethodInfo ForJob = AccessTools.DeclaredMethod(Context, "For");
    private static readonly FieldInfo Destination = AccessTools.DeclaredField(Context, "b");

    internal static void Install(Harmony h)
    {
        if (Stat == null || Selected == null || Items == null || Aboard == null || Hauls == null || ForJob == null || Destination == null)
            throw new MissingMemberException("Vehicle cargo bindings");
        Type ui = Bridge.Vif("VehicleInteriorFramework.InteriorCaravanSelection");
        h.Patch(AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.InteriorCargoTabHeader"), "Prefix"),
            prefix: Hook(nameof(Header)));
        h.Patch(AccessTools.DeclaredMethod(ui, "MassCapacity"), prefix: Hook(nameof(DialogCapacity)));
        h.Patch(AccessTools.DeclaredMethod(ui, "DrawInteriorCargoCapacity"), prefix: Hook(nameof(DrawCapacity)));
        h.Patch(AccessTools.DeclaredMethod(ui, "InteriorInfoStats"), prefix: Hook(nameof(InfoStats)));
        h.Patch(AccessTools.DeclaredMethod(Plan, "Start"), prefix: Hook(nameof(Start)));
        h.Patch(AccessTools.DeclaredMethod(Plan, "TryDestination"), postfix: Hook(nameof(LimitDestination)));
        h.Patch(AccessTools.DeclaredMethod(Plan, "SpaceAt"), postfix: Hook(nameof(LimitDelivery)));
        h.Patch(AccessTools.DeclaredMethod(Plan, "ReadyToLeave"), postfix: Hook(nameof(Ready)));
        h.Patch(AccessTools.DeclaredMethod(Plan, "Send"), prefix: Hook(nameof(Send)));

        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(Payload), name);
    }

    private static bool Enabled(Pawn pawn) => Bridge.Active && Vehicle.IsInstanceOfType(pawn) && Hull.HasInterior(pawn);

    internal static float Capacity(Pawn vehicle) => (float)Stat.Invoke(vehicle, new[] { Cargo.GetValue(null) });

    // Single physical inventory for the dialog, normal packing validation and
    // force approval. Unlike VIF's packing rows this includes personal effects.
    internal static IEnumerable<Thing> Contents(Pawn vehicle)
    {
        var seen = new HashSet<Thing>(ReferenceEqualityComparer.Instance);
        bool Include(Thing t) => t != null && !t.Destroyed && t.def.category == ThingCategory.Item &&
            t.stackCount > 0 && seen.Add(t);
        foreach (Thing item in (List<Thing>)Items.Invoke(null, new object[] { vehicle }))
            if (Include(item)) yield return item;
        // InteriorCargo.Items returns an empty list for vehicles without cabins.
        if (vehicle.inventory != null)
            foreach (Thing item in vehicle.inventory.innerContainer)
                if (Include(item)) yield return item;
        foreach (Pawn rider in (IEnumerable<Pawn>)Aboard.GetValue(vehicle))
            if (rider.inventory != null)
                foreach (Thing item in rider.inventory.innerContainer)
                    if (Include(item)) yield return item;
    }

    internal static float Sum(IEnumerable<Thing> items, Func<Thing, float> mass) =>
        (float)items.Distinct().Sum(t => (double)mass(t) * t.stackCount);

    private static float Mass(Thing item) => item.GetStatValue(StatDefOf.Mass);
    internal static float Used(Pawn vehicle) => Sum(Contents(vehicle), Mass);

    // Search in whole units, comparing at the same float precision as the VF stat.
    internal static int Allow(float capacity, float used, float incoming, float unit, int requested)
    {
        if (!float.IsFinite(capacity) || !(used >= 0) || !(incoming >= 0) || !(unit >= 0) ||
            !float.IsFinite(unit) || used + incoming > capacity || requested <= 0) return 0;
        int low = 0, high = requested;
        while (low < high)
        {
            int mid = low + (int)((high - (long)low + 1) / 2);
            if ((float)((double)used + incoming + (double)mid * unit) <= capacity) low = mid;
            else high = mid - 1;
        }
        return low;
    }

    internal static bool Fits(Pawn vehicle, Thing item, int count) =>
        count > 0 && item != null && count <= item.stackCount &&
        Allow(Capacity(vehicle), Used(vehicle), 0, Mass(item), count) == count;

    internal static bool CanDepart(Pawn vehicle) =>
        !Enabled(vehicle) || Allow(Capacity(vehicle), Used(vehicle), 0, 0, 1) == 1;

    internal static bool DepartureFits(Pawn vehicle, IEnumerable<Thing> actual) =>
        Allow(Capacity(vehicle), Sum(actual, Mass), 0, 0, 1) == 1;

    // The selected counts are final totals. VIF unloads excess goods before loading.
    // Adding the current inventory again would reject legitimate unloading orders.
    internal static bool ManifestFits(IEnumerable<Pawn> vehicles, IEnumerable<TransferableOneWay> rows)
    {
        if (!vehicles.Any(Enabled)) return true;
        return SelectionFits(vehicles.Select(Capacity).ToArray(), rows
            .Where(row => row.CountToTransfer > 0 && row.AnyThing is not Pawn)
            .Select(row => (Mass(row.AnyThing), row.CountToTransfer)));
    }

    // Necessary bounds only. Actual distribution depends on reachable cells, current
    // stock and simultaneous hauls. Leave those decisions to the VIF planner.
    internal static bool SelectionFits(float[] capacities, IEnumerable<(float unit, int count)> rows)
    {
        if (capacities.Any(c => !float.IsFinite(c) || c < 0)) return false;
        double total = 0;
        foreach (var (unit, count) in rows)
        {
            int left = count;
            foreach (float capacity in capacities)
            {
                left -= Allow(capacity, 0, 0, unit, left);
                if (left == 0) break;
            }
            if (left != 0) return false;
            total += (double)unit * count;
        }
        return (float)total <= capacities.Sum();
    }

    private static bool Start(List<TransferableOneWay> rows, IEnumerable<Pawn> vehicles)
    {
        if (!Bridge.Active || ManifestFits(vehicles, rows)) return true;
        Messages.Message("TooBigCaravanMassUsage".Translate(), MessageTypeDefOf.RejectInput, false);
        return false;
    }

    private static void LimitDestination(object __instance, Thing item, Map map, ref int fits, ref bool __result)
    {
        if (!__result || !Bridge.Active || item is Pawn) return;
        Pawn vehicle = Bridge.Vehicle(map);
        if (!Enabled(vehicle)) return;
        float pending = 0;
        foreach (var (carrier, job) in (List<(Pawn, Job)>)Hauls.Invoke(__instance, null))
        {
            if (job.targetB.HasThing || Destination.GetValue(ForJob.Invoke(null, new object[] { job })) != map) continue;
            Thing goods = carrier.carryTracker?.CarriedThing ?? job.targetC.Thing;
            if (goods != null && goods is not Pawn) pending += Mass(goods) * job.count;
        }
        fits = Allow(Capacity(vehicle), Used(vehicle), pending, Mass(item), fits);
        __result = fits > 0;
    }

    // SpaceAt also runs in VIF's per-cell search. Only reweigh an actual delivery.
    private static void LimitDelivery(Thing item, Map map, ref int __result)
    {
        if (__result <= 0 || !Bridge.Active || item is Pawn || item.ParentHolder is not Pawn_CarryTracker) return;
        Pawn vehicle = Bridge.Vehicle(map);
        if (Enabled(vehicle)) __result = Allow(Capacity(vehicle), Used(vehicle), 0, Mass(item), __result);
    }

    private static void Ready(LordJob_FormAndSendCaravan __instance, IEnumerable<Pawn> ___vehicles,
        ref string ___packingProblem, ref bool __result)
    {
        if (!__result || !Bridge.Active) return;
        int code = CheckDeparture(__instance, ___vehicles);
        if (code != 1)
        {
            __result = false;
            ___packingProblem = CaravanBridge.ForceFailure(code);
        }
    }

    private static int CheckDeparture(LordJob_FormAndSendCaravan job, IEnumerable<Pawn> vehicles) =>
        CaravanBridge.ForceApproved(job) && Bridge.Host ? CaravanBridge.Recheck(job) :
            vehicles.All(CanDepart) ? 1 : -6;

    private static bool Send(LordJob_FormAndSendCaravan __instance, IEnumerable<Pawn> ___vehicles) =>
        !Bridge.Active || CheckDeparture(__instance, ___vehicles) == 1;

    private static bool Header(ITab __0, ref float curY, float width, ref bool __result)
    {
        if (!Bridge.Active || Selected.Invoke(null, new object[] { __0 }) is not Pawn vehicle || !Enabled(vehicle))
            return true;
        var goods = Contents(vehicle).ToList();
        Widgets.Label(new UnityEngine.Rect(0, curY, width, 22f), "MassCarried".Translate(
            Sum(goods, Mass).ToString("0.##"), Capacity(vehicle).ToString("0.##")));
        curY += 22f;
        Widgets.Label(new UnityEngine.Rect(0, curY, width, 22f),
            StatDefOf.MarketValue.LabelCap + ": " + goods.Sum(t => t.MarketValue * t.stackCount).ToString("F0"));
        curY += 22f;
        __result = false;
        return false;
    }

    // Skip only VIF's infinity replacements. VF draws its live vehicle stats.
    private static bool DrawCapacity(TransferableOneWay trad, ref bool __result)
    {
        if (!Bridge.Active || !Enabled(trad?.AnyThing as Pawn)) return true;
        __result = true;
        return false;
    }

    private static bool InfoStats(Pawn __1) => !Enabled(__1);

    private static bool DialogCapacity(Dialog_FormCaravan __0, ref float __1, ref string __2)
    {
        if (!Bridge.Active || __0.transferables == null) return true;
        var vehicles = __0.transferables.Where(t => t.CountToTransfer > 0)
            .SelectMany(t => t.things).Where(Vehicle.IsInstanceOfType).Cast<Pawn>().Distinct().ToList();
        if (!vehicles.Any(Enabled)) return true;
        __1 = vehicles.Sum(Capacity);
        __2 = string.Join("\n", vehicles.Select(v => v.LabelShortCap + "  " + Capacity(v).ToStringMass()));
        return false;
    }
}
