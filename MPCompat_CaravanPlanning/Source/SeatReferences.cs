using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace Aetherion.CaravanPlanning;

internal static class SeatReferences
{
    private sealed record Bindings(
        Type Vehicle, Type Dialog, FieldInfo Handlers, FieldInfo HandlerVehicle, FieldInfo HandlerId, FieldInfo Role,
        FieldInfo Occupants, FieldInfo SeatHandler, FieldInfo SeatPawn, FieldInfo DialogVehicle,
        FieldInfo Draft, FieldInfo Confirmed, MethodInfo GetAssignments);

    private static Bindings bindings;

    internal static bool Install(Harmony harmony)
    {
        var framework = AccessTools.TypeByName("Vehicles.VehiclePawn")?.Assembly;
        var compatibility = AccessTools.TypeByName("ColonyTogether.VehicleFrameworkCompatibility");
        if (framework == null || compatibility == null)
            return false;

        var vehicle = framework.GetType("Vehicles.VehiclePawn");
        var handler = framework.GetType("Vehicles.VehicleRoleHandler");
        var seat = framework.GetType("Vehicles.AssignedSeat");
        var assignment = framework.GetType("Vehicles.VehicleAssignment");
        var caravan = framework.GetType("Vehicles.CaravanHelper");
        var dialog = framework.GetType("Vehicles.World.Dialog_AssignSeats");
        var targeting = compatibility.GetNestedType("Targeting", BindingFlags.Public | BindingFlags.NonPublic);
        if (vehicle == null || handler == null || seat == null || assignment == null ||
            caravan == null || dialog == null || targeting == null)
            return false;

        var afterLoad = AccessTools.DeclaredMethod(compatibility, "AfterLoad", new[] { typeof(Thing), targeting });
        var resolved = new Bindings(
            vehicle, dialog, Field(vehicle, "handlers"), Field(handler, "vehicle"),
            Field(handler, "uniqueID"), Field(handler, "roleKey"), Field(handler, "thingOwner"), Field(seat, "handler"),
            Field(seat, "pawn"), Field(dialog, "vehicle"), Field(dialog, "assigner"),
            Field(caravan, "assignedSeats"),
            AccessTools.DeclaredMethod(assignment, "GetAssignments", new[] { vehicle }));
        if (afterLoad == null || resolved.Handlers == null || resolved.HandlerVehicle == null ||
            resolved.HandlerId?.FieldType != typeof(int) || resolved.Role?.FieldType != typeof(string) || resolved.Occupants == null ||
            resolved.SeatHandler?.FieldType != handler || resolved.SeatHandler.IsInitOnly ||
            resolved.SeatPawn?.FieldType != typeof(Pawn) || resolved.DialogVehicle?.FieldType != vehicle ||
            resolved.Draft?.FieldType != assignment || resolved.Confirmed?.FieldType != assignment ||
            resolved.GetAssignments == null)
            return false;

        bindings = resolved;
        harmony.Patch(afterLoad, postfix: new HarmonyMethod(typeof(SeatReferences), nameof(AfterLoad)));
        return true;
    }

    private static FieldInfo Field(Type type, string name) => AccessTools.DeclaredField(type, name);

    private static void AfterLoad(Thing __0)
    {
        if (!bindings.Vehicle.IsInstanceOfType(__0) || Find.WindowStack == null)
            return;

        Rebind(__0, bindings.Confirmed.GetValue(null));
        foreach (var window in Find.WindowStack.Windows)
        {
            if (bindings.Dialog.IsInstanceOfType(window) &&
                ReferenceEquals(bindings.DialogVehicle.GetValue(window), __0))
                Rebind(__0, bindings.Draft.GetValue(window));
        }
    }

    private static void Rebind(Thing vehicle, object assignments)
    {
        if (assignments == null || bindings.Handlers.GetValue(vehicle) is not IList handlers ||
            bindings.GetAssignments.Invoke(assignments, new object[] { vehicle }) is not IList seats)
            return;

        foreach (var seat in seats)
        {
            var previous = bindings.SeatHandler.GetValue(seat);
            if (previous == null || handlers.Contains(previous) ||
                !ReferenceEquals(bindings.HandlerVehicle.GetValue(previous), vehicle))
                continue;

            var id = (int)bindings.HandlerId.GetValue(previous);
            if (id < 0)
                continue;

            var matches = handlers.Cast<object>().Where(handler => handler != null &&
                ReferenceEquals(bindings.HandlerVehicle.GetValue(handler), vehicle) &&
                (int)bindings.HandlerId.GetValue(handler) == id).Take(2).ToArray();
            if (matches.Length != 1 || bindings.Role.GetValue(previous) is not string key ||
                string.IsNullOrEmpty(key) || key != (string)bindings.Role.GetValue(matches[0]))
                continue;

            // An occupied seat is only carried forward when the same pawn still occupies it.
            var pawn = (Pawn)bindings.SeatPawn.GetValue(seat);
            if (pawn == null || (ContainsPawn(previous, pawn) && !ContainsPawn(matches[0], pawn)))
                continue;

            // Both VehicleAssignment indexes share this seat object. Changing only its handler
            // keeps the vehicle and pawn keys intact and does not add a seat or board a pawn.
            bindings.SeatHandler.SetValue(seat, matches[0]);
        }
    }

    private static bool ContainsPawn(object handler, Pawn pawn) =>
        bindings.Occupants.GetValue(handler) is IEnumerable occupants &&
        occupants.OfType<Pawn>().Any(occupant => occupant.thingIDNumber == pawn.thingIDNumber);
}
