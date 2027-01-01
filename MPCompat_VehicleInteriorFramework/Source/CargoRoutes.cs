using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

internal static class CargoRoutes
{
    private static readonly Type Caravan = Bridge.Vf("Vehicles.World.VehicleCaravan");
    private static readonly Type Launcher = Bridge.Vf("Vehicles.CompVehicleLauncher");
    private static readonly Type Vehicle = Bridge.Vf("Vehicles.VehiclePawn");
    private static readonly Type Loader = Bridge.Vf("Vehicles.Dialog_LoadCargo");
    private static readonly PropertyInfo Vehicles = AccessTools.Property(Caravan, "VehiclesListForReading");
    private static readonly PropertyInfo Lead = AccessTools.Property(Caravan, "LeadVehicle");

    internal static MethodInfo[] Targets()
    {
        Type plan = Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan");
        var predicate = plan.GetNestedTypes(AccessTools.all).SelectMany(t => t.GetMethods(AccessTools.all))
            .Single(m => m.Name.StartsWith("<TryHaul>b__", StringComparison.Ordinal) &&
                m.ReturnType == typeof(bool) && m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType == Bridge.Vf("Vehicles.VehiclePawn"));
        // VIF normally excludes interior vehicles from inventory deliveries. Only widen
        // the specific predicate whose job is to skip a vehicle with an open interior.
        var tryMap = AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.InteriorCargo"), "TryGetMap");
        if (!PatchProcessor.GetOriginalInstructions(predicate).Any(i => i.Calls(tryMap)))
            throw new MissingMethodException("Unexpected VIF packing filter");
        return new[] {
            predicate,
            AccessTools.Method(typeof(MassUtility), nameof(MassUtility.CountToPickUpUntilOverEncumbered), new[] {typeof(Pawn), typeof(Thing)}),
            AccessTools.Method(typeof(CaravanExitMapUtility), nameof(CaravanExitMapUtility.CanExitMapAndJoinOrCreateCaravanNow)),
            AccessTools.Method(typeof(CaravanExitMapUtility), nameof(CaravanExitMapUtility.ExitMapAndJoinOrCreateCaravan)),
            AccessTools.DeclaredMethod(Launcher, "CanLaunchWithCargoCapacity"),
            AccessTools.DeclaredMethod(Launcher, "Launch"),
            AccessTools.DeclaredMethod(Caravan, "Launch"),
            AccessTools.DeclaredMethod(Bridge.Vf("Vehicles.World.VehicleCaravan_PathFollower"), "StartPath"),
            AccessTools.DeclaredMethod(Bridge.Vf("Vehicles.JobDriverLoadVehicleBase"), "AddItemToVehicle"),
            AccessTools.PropertyGetter(Loader, "MassUsage"),
            AccessTools.DeclaredMethod(Loader, "Accept"),
            AccessTools.DeclaredMethod(Loader, "PackInstantly"),
            AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.InteriorCargoLoadingCommands"), "Postfix")
        };
    }

    internal static void Install(Harmony h)
    {
        var methods = Targets();
        if (Vehicles == null || Lead == null || methods.Any(m => m == null))
            throw new MissingMemberException("Cargo travel paths");
        HarmonyMethod First(string method) => new(typeof(CargoRoutes), method) { priority = Priority.First };
        HarmonyMethod Last(string method) => new(typeof(CargoRoutes), method) { priority = Priority.Last };
        h.Patch(methods[0], postfix: Last(nameof(IncludeBox)));
        h.Patch(methods[1], postfix: Last(nameof(LimitPickup)));
        h.Patch(methods[2], postfix: Last(nameof(ExitAllowed)));
        h.Patch(methods[3], prefix: First(nameof(Exit)));
        h.Patch(methods[4], postfix: Last(nameof(FlightAllowed)));
        h.Patch(methods[5], prefix: First(nameof(Launch)));
        h.Patch(methods[6], prefix: First(nameof(LaunchFromCaravan)));
        h.Patch(methods[7], prefix: First(nameof(StartPath)));
        h.Patch(methods[8], prefix: First(nameof(Deliver)));
        h.Patch(methods[9], postfix: Last(nameof(LoadingMass)));
        h.Patch(methods[10], prefix: First(nameof(ConfirmLoad)));
        h.Patch(methods[11], prefix: First(nameof(ConfirmLoad)));
        h.Patch(methods[12], prefix: First(nameof(FilterLoadingCommands)));
    }

    // VIF removes VF's Load Cargo/Cancel gizmos. A linked shelf has a real
    // receiving path, so keep the original VF commands and CT's cargo relay.
    private static bool FilterLoadingCommands(Pawn __0) => !Boxed(__0);

    private static bool Boxed(Pawn vehicle) => Vehicle.IsInstanceOfType(vehicle) && Bridge.Active && Hull.HasInterior(vehicle) &&
        CargoBox.Present(Bridge.Interior(vehicle));

    // Refuse the delivery before the driver transfers the stack. Do not patch general
    // ThingOwner insertion, which also runs during save loading and emergency recovery.
    private static bool Deliver(Pawn __0, Thing __1) => __1 is Pawn || !Boxed(__0) ||
        Payload.Fits(__0, __1, __1.stackCount);

    private static void LoadingMass(Pawn ___vehicle, ref float __result)
    {
        if (Boxed(___vehicle))
            __result += Math.Max(0f, Payload.Used(___vehicle) - MassUtility.InventoryMass(___vehicle));
    }

    private static bool ConfirmLoad(Pawn ___vehicle, List<TransferableOneWay> ___transferables)
    {
        if (!Boxed(___vehicle)) return true;
        double extra = ___transferables.Where(t => t.CountToTransfer > 0 && t.AnyThing is not Pawn)
            .Sum(t => (double)t.AnyThing.GetStatValue(StatDefOf.Mass) * t.CountToTransfer);
        if (extra == 0 || Payload.Allow(Payload.Capacity(___vehicle), Payload.Used(___vehicle), 0, (float)extra, 1) == 1)
            return true;
        Messages.Message("TooBigCaravanMassUsage".Translate(), MessageTypeDefOf.RejectInput, false);
        return false;
    }

    // Keep VIF's real pickup, reservations, delivery, stack tracking and unloading.
    // Send goods into the existing inventory when the floor has a linked terminal.
    internal static IEnumerable<Map> FloorDestinations(IEnumerable<Map> maps) =>
        maps.Where(map => !Boxed(Bridge.Vehicle(map)));

    private static void IncludeBox(Pawn __0, ref bool __result)
    {
        if (!__result && Boxed(__0)) __result = true;
    }

    private static void LimitPickup(Pawn __0, Thing __1, ref int __result)
    {
        if (__result <= 0 || __1 == null || !Boxed(__0)) return;
        __result = Payload.Allow(Payload.Capacity(__0), Payload.Used(__0), 0,
            __1.GetStatValue(StatDefOf.Mass), __result);
    }

    private static bool Allowed(Pawn vehicle) => vehicle == null || Payload.CanDepart(vehicle);

    private static bool Depart(Pawn vehicle)
    {
        if (Allowed(vehicle)) return true;
        Messages.Message("TooBigCaravanMassUsage".Translate(), MessageTypeDefOf.RejectInput, false);
        return false;
    }

    private static void ExitAllowed(Pawn __0, ref bool __result)
    {
        if (__result && !Allowed(__0)) __result = false;
    }

    private static bool Exit(Pawn __0) => Depart(__0);

    private static void FlightAllowed(ThingComp __instance, ref string __0, ref bool __result)
    {
        if (!__result || Allowed(__instance.parent as Pawn)) return;
        __0 = "TooBigCaravanMassUsage".Translate();
        __result = false;
    }

    private static bool Launch(ThingComp __instance) => Depart(__instance.parent as Pawn);
    private static bool LaunchFromCaravan(object __instance) => !Bridge.Active || Depart(Lead.GetValue(__instance) as Pawn);

    // Check a new route once per order, never scan all interior items each movement tick.
    private static bool StartPath(object ___caravan)
    {
        if (!Bridge.Active || Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive)
            return true;
        return ((IEnumerable<Pawn>)Vehicles.GetValue(___caravan)).All(Depart);
    }
}
