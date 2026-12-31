using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using Verse;

internal static class SeatProbe
{
    private static WindowStack windows;
    private static bool Windows(ref WindowStack __result) { __result = windows; return false; }
    private static bool SkipRefresh() => false;
    internal static void Run(Action<bool, string> check)
    {
        var workshop = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
        var frameworkDir = Path.Combine(workshop, "3014915404/1.7/Assemblies");
        var colonyTogetherDir = Path.Combine(workshop, "3825809806");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (var dir in new[] { frameworkDir, Path.Combine(colonyTogetherDir, "Assemblies"),
                Path.Combine(colonyTogetherDir, "Compat/Api/Assemblies") })
            {
                var file = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(file))
                    return context.LoadFromAssemblyPath(file);
            }
            return null;
        };

        var plugin = Assembly.Load("Aetherion.CaravanPlanning");
        var patch = plugin.GetType("Aetherion.CaravanPlanning.SeatReferences", true);
        object Invoke(string method, params object[] args) => AccessTools.Method(patch, method).Invoke(null, args);
        var harmony = new Harmony("probe.caravan.seats");
        check(Invoke("Install", harmony) is false, "seat integration stays optional when Vehicle Framework is absent");

        var vf = Assembly.LoadFrom(Path.Combine(frameworkDir, "Vehicles.dll"));
        var ct = Assembly.LoadFrom(Path.Combine(colonyTogetherDir, "Assemblies/ColonyTogether.Prototype.dll"));
        var ctCompatibility = ct.GetType("ColonyTogether.VehicleFrameworkCompatibility", true);
        var afterLoad = AccessTools.DeclaredMethod(ctCompatibility, "AfterLoad");
        check(Invoke("Install", harmony) is true && Harmony.GetPatchInfo(afterLoad).Owners.Contains(harmony.Id),
            "real ColonyTogether reload hook and Vehicle Framework types bind");
        check(!plugin.GetReferencedAssemblies().Any(a => a.Name == "Vehicles"),
            "standalone DLL has no Vehicle Framework dependency");

        var vehicleType = vf.GetType("Vehicles.VehiclePawn", true);
        var handlerType = vf.GetType("Vehicles.VehicleRoleHandler", true);
        var assignmentType = vf.GetType("Vehicles.VehicleAssignment", true);
        var seatType = vf.GetType("Vehicles.AssignedSeat", true);
        var dialogType = vf.GetType("Vehicles.World.Dialog_AssignSeats", true);
        var vehicle = (Pawn)RuntimeHelpers.GetUninitializedObject(vehicleType);
        var otherVehicle = (Pawn)RuntimeHelpers.GetUninitializedObject(vehicleType);
        var handlers = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(handlerType));
        AccessTools.Field(vehicleType, "handlers").SetValue(vehicle, handlers);
        var draft = Activator.CreateInstance(assignmentType);
        var dialog = RuntimeHelpers.GetUninitializedObject(dialogType);
        AccessTools.Field(dialogType, "vehicle").SetValue(dialog, vehicle);
        AccessTools.Field(dialogType, "assigner").SetValue(dialog, draft);
        var setAssignment = AccessTools.Method(assignmentType, "SetAssignment");
        var getAssignments = AccessTools.Method(assignmentType, "GetAssignments");
        var count = AccessTools.Method(dialogType, "PreAssignedCount");

        Pawn PawnWithId(int id)
        {
            var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            pawn.thingIDNumber = id;
            return pawn;
        }

        object Handler(Pawn owner, int id, Pawn occupant = null)
        {
            var handler = RuntimeHelpers.GetUninitializedObject(handlerType);
            AccessTools.Field(handlerType, "vehicle").SetValue(handler, owner);
            AccessTools.Field(handlerType, "uniqueID").SetValue(handler, id);
            AccessTools.Field(handlerType, "roleKey").SetValue(handler, "driver");
            var contents = new ThingOwner<Pawn>((IThingHolder)handler);
            if (occupant != null)
                ((IList)AccessTools.Field(contents.GetType(), "innerList").GetValue(contents)).Add(occupant);
            AccessTools.Field(handlerType, "thingOwner").SetValue(handler, contents);
            return handler;
        }

        var planned = PawnWithId(11);
        var riding = PawnWithId(12);
        var leaving = PawnWithId(13);
        var oldPlanned = Handler(vehicle, 1);
        var oldRiding = Handler(vehicle, 2, riding);
        var oldLeaving = Handler(vehicle, 3, leaving);
        var oldGoneRole = Handler(vehicle, 4);
        var oldDuplicate = Handler(vehicle, 5);
        var seatPawn = new[] { planned, riding, leaving, PawnWithId(14), PawnWithId(15) };
        var oldHandlers = new[] { oldPlanned, oldRiding, oldLeaving, oldGoneRole, oldDuplicate };
        foreach (var pair in seatPawn.Zip(oldHandlers))
            setAssignment.Invoke(draft, new[] { Activator.CreateInstance(seatType, pair.First, pair.Second) });

        var newPlanned = Handler(vehicle, 1);
        var newRiding = Handler(vehicle, 2, PawnWithId(riding.thingIDNumber));
        var newLeaving = Handler(vehicle, 3);
        var newDuplicate = Handler(vehicle, 5);
        foreach (var handler in new[] { newRiding, newLeaving, newDuplicate, Handler(vehicle, 5),
            Handler(otherVehicle, 4), newPlanned })
            handlers.Add(handler);
        int Count(object handler) => (int)count.Invoke(dialog, new[] { handler });

        check(Count(newPlanned) == 0 && Count(newRiding) == 0,
            "replaced handlers reproduce Vehicle Framework losing both driver counts");
        // Call the actual patched CT method with only its game-world refresh suppressed.
        windows = (WindowStack)RuntimeHelpers.GetUninitializedObject(typeof(WindowStack));
        AccessTools.GetDeclaredFields(typeof(WindowStack)).First(f => f.FieldType == typeof(List<Window>) && !f.IsStatic)
            .SetValue(windows, new List<Window> { (Window)dialog });
        harmony.Patch(AccessTools.PropertyGetter(typeof(Find), "WindowStack"),
            prefix: new HarmonyMethod(typeof(SeatProbe), nameof(Windows)));
        harmony.Patch(afterLoad, prefix: new HarmonyMethod(typeof(SeatProbe), nameof(SkipRefresh)));
        var confirmed = AccessTools.Field(vf.GetType("Vehicles.CaravanHelper"), "assignedSeats").GetValue(null);
        setAssignment.Invoke(confirmed, new[] { Activator.CreateInstance(seatType, planned, oldPlanned) });
        afterLoad.Invoke(null, new object[] { otherVehicle, null });
        check(Count(newPlanned) == 0, "another vehicle's refresh leaves this draft alone");
        afterLoad.Invoke(null, new object[] { vehicle, null });
        afterLoad.Invoke(null, new object[] { vehicle, null });
        var confirmedSeat = ((IList)getAssignments.Invoke(confirmed, new object[] { vehicle }))[0];
        check(ReferenceEquals(AccessTools.Field(seatType, "handler").GetValue(confirmedSeat), newPlanned),
            "confirmed seat also survives a second refresh");
        check(Count(newPlanned) == 1 && Count(newRiding) == 1,
            "manual and boarded driver seats survive reload without duplicates");
        check(Count(newLeaving) == 0 && Count(newDuplicate) == 0 && Count(handlers[4]) == 0,
            "departed rider, ambiguous handler and different vehicle are not rebound");
        var seat = ((IList)getAssignments.Invoke(draft, new object[] { vehicle }))[0];
        check(ReferenceEquals(AccessTools.Field(seatType, "handler").GetValue(seat), newPlanned) &&
            ReferenceEquals(AccessTools.Field(seatType, "pawn").GetValue(seat), planned),
            "rebind preserves the original pawn and assignment entry");
        var changed = Handler(vehicle, 1);
        AccessTools.Field(handlerType, "roleKey").SetValue(changed, "passenger");
        handlers.Remove(newPlanned);
        handlers.Add(changed);
        afterLoad.Invoke(null, new object[] { vehicle, null });
        check(Count(changed) == 0, "a driver cannot be rebound to a different role");
        harmony.UnpatchAll(harmony.Id);
    }
}
