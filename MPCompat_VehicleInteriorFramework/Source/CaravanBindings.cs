using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace MPCompat_VehicleInteriorFramework;

internal static partial class CaravanBridge
{
    internal sealed class Bindings
    {
        internal readonly Type Vehicle = Bridge.Vf("Vehicles.VehiclePawn");
        internal readonly MethodInfo Form, Reform, AskLeave, DebugForm, ConfirmVif, Send, SendHelper, Check, Seats,
            CanOperate, AssignSeat, ResolveSeats, Crew, Start, Dirty, MapRoute, TryHaul, OpenInterior;
        internal readonly FieldInfo Formation, FormationPawns, Handlers, Assignments, Role, SeatHandler, JobVehicles, JobPassengers;
        internal readonly PropertyInfo Dialog, Lead, Destination, Aboard, AllAssignments, Slots;
        internal readonly ConstructorInfo SeatConstructor;
        private readonly FieldInfo authority, worldReachability;
        private readonly PropertyInfo worldPathGrid;
        private readonly MethodInfo worldPassable, worldCanReach;
        private readonly PropertyInfo settlement, active;
        private readonly MethodInfo group, mayControl, descendants;
        private readonly object command;

        internal Bindings()
        {
            Type roleHandler = Bridge.Vf("Vehicles.VehicleRoleHandler");
            Type assignedSeat = Bridge.Vf("Vehicles.AssignedSeat");
            Type formationClass = Bridge.Vf("Vehicles.World.CaravanFormation");
            Type formationInfo = Bridge.Vf("Vehicles.World.FormationInfo");
            Type selection = Bridge.Vif("VehicleInteriorFramework.InteriorCaravanSelection");
            Type job = Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan");
            Type caravanHelper = Bridge.Vf("Vehicles.CaravanHelper");
            Type vehicleList = typeof(List<>).MakeGenericType(Vehicle);
            Type seatEnumerable = typeof(IEnumerable<>).MakeGenericType(assignedSeat);

            Form = Method(Bridge.Vf("Vehicles.World.VehicleCaravanFormingUtility"), "StartFormingCaravan",
                typeof(List<TransferableOneWay>), typeof(IntVec3).MakeByRefType(), typeof(IntVec3).MakeByRefType(),
                typeof(PlanetTile).MakeByRefType(), typeof(PlanetTile).MakeByRefType());
            Reform = Method(formationClass, "ReformInstantly");
            AskLeave = Method(formationClass, "TryShowConfirmLeaveVehiclesDialog", typeof(Dialog_FormCaravan));
            DebugForm = Method(typeof(Dialog_FormCaravan), "DebugTryFormCaravanInstantly");
            ConfirmVif = Method(selection, "ConfirmReform", typeof(Dialog_FormCaravan), typeof(bool).MakeByRefType());
            Check = Method(formationClass, "CheckForErrors");
            Send = Method(formationClass, "TrySendVehicleCaravan", typeof(Dialog_FormCaravan));
            SendHelper = AccessTools.GetDeclaredMethods(formationClass).Single(method =>
                method.Name.StartsWith("<TrySendVehicleCaravan>g__TryFormAndSendCaravan|", StringComparison.Ordinal) &&
                method.IsStatic && method.ReturnType == typeof(bool) && method.GetParameters().Length == 0);
            Formation = Field(formationClass, "formation");
            FormationPawns = Field(formationInfo, "pawns");
            Dialog = Property(formationInfo, "Dialog");
            Lead = Property(formationInfo, "LeadVehicle");
            Destination = Property(formationInfo, "DestinationTile");
            Seats = Method(Bridge.Ct("VehicleCaravanForm"), "Seats", typeof(IEnumerable<Pawn>));
            Aboard = Property(Vehicle, "AllPawnsAboard");
            Handlers = Field(Vehicle, "handlers");
            Role = Field(roleHandler, "role");
            Slots = Property(Role.FieldType, "Slots");
            CanOperate = Method(roleHandler, "CanOperateRole", typeof(Pawn));
            Assignments = Field(caravanHelper, "assignedSeats");
            if (Assignments.IsInitOnly) throw new InvalidOperationException("Vehicle seat assignment scope cannot be restored.");
            AssignSeat = Method(Assignments.FieldType, "SetAssignment", assignedSeat);
            AllAssignments = Property(Assignments.FieldType, "AllAssignments");
            SeatHandler = Field(assignedSeat, "handler");
            SeatConstructor = AccessTools.Constructor(assignedSeat, new[] { typeof(Pawn), roleHandler }) ??
                throw new MissingMethodException(assignedSeat.FullName, ".ctor");
            ResolveSeats = Method(job, "ResolveSeats", vehicleList, typeof(List<Pawn>), seatEnumerable);
            Crew = Method(job, "CrewAvailable", vehicleList, typeof(List<Pawn>));
            Start = Method(job, "Start", typeof(List<TransferableOneWay>), vehicleList, typeof(IntVec3),
                typeof(IntVec3), typeof(PlanetTile), typeof(PlanetTile), typeof(bool));
            OpenInterior = Method(Bridge.Vif("VehicleInteriorFramework.InteriorCargo"), "TryGetMap",
                Vehicle, typeof(Map).MakeByRefType());
            JobVehicles = Field(job, "vehicles");
            JobPassengers = Field(job, "passengers");
            TryHaul = Method(job, "TryHaul", typeof(Pawn), typeof(Thing), typeof(int), typeof(IEnumerable<Map>),
                typeof(HashSet<Thing>), typeof(Dictionary<,>).MakeGenericType(Vehicle, typeof(float)),
                typeof(Job).MakeByRefType(), typeof(bool), typeof(bool));
            Dirty = Method(Bridge.Ct("NativeJournal"), "MarkDirty", typeof(IEnumerable<Thing>));
            Type definition = Bridge.Vf("Vehicles.VehicleDef");
            Type grid = Bridge.Vf("Vehicles.World.WorldVehiclePathGrid");
            worldPathGrid = Property(grid, "Instance");
            worldReachability = Field(grid, "reachability");
            worldPassable = Method(grid, "Passable", typeof(PlanetTile), definition);
            worldCanReach = Method(worldReachability.FieldType, "CanReach", definition, typeof(PlanetTile), typeof(PlanetTile));
            MapRoute = Method(Bridge.Vf("Vehicles.VehicleReachabilityUtility"), "CanReachVehicle", Vehicle,
                typeof(LocalTargetInfo), typeof(PathEndMode), typeof(Danger), typeof(TraverseMode));

            authority = Field(Bridge.Ct("Bridge"), "Host");
            settlement = Property(authority.FieldType, "Settlement");
            active = Property(settlement.PropertyType, "Active");
            group = Method(settlement.PropertyType, "Group", typeof(int));
            Type act = Bridge.Ct("Act");
            command = Enum.Parse(act, "Command");
            mayControl = Method(Bridge.Ct("OwnershipRule"), "May", settlement.PropertyType, typeof(int), act, typeof(Thing));
            descendants = Method(Bridge.Ct("OwnershipLifecycle"), "Descendants", typeof(Thing));
        }

        internal bool WorldRoute(Pawn[] vehicles, PlanetTile start, PlanetTile destination)
        {
            object grid = worldPathGrid.GetValue(null);
            object reachability = grid == null ? null : worldReachability.GetValue(grid);
            return reachability != null && vehicles.All(vehicle =>
                worldPassable.Invoke(grid, new object[] { start, vehicle.def }) is true &&
                (!destination.Valid || worldCanReach.Invoke(reachability,
                    new object[] { vehicle.def, start, destination }) is true));
        }

        // Match CT's native caravan invariant, including ownership of carried items.
        internal bool Controls(int sender, Thing thing)
        {
            object host = authority.GetValue(null);
            object data = host == null ? null : settlement.GetValue(host);
            if (data == null || thing == null) return false;
            // CT's public API takes a player slot. Its internal command rule takes
            // SettlementData.Group(slot), including for every carried object.
            bool colonies = active.GetValue(data) is true;
            if (group.Invoke(data, new object[] { sender }) is not int actor || (colonies && actor <= 0))
                return false;
            return MayPack(data, actor, colonies, thing);
        }

        // Tick callbacks have no requesting player. Check the colony that
        // approved the job, never the player whose command happened to run last.
        internal bool ColonyControls(int colony, Thing thing)
        {
            object host = authority.GetValue(null);
            object data = host == null ? null : settlement.GetValue(host);
            if (data == null || thing == null || colony < 0) return false;
            bool colonies = active.GetValue(data) is true;
            return colonies == (colony > 0) && MayPack(data, colony, colonies, thing);
        }

        private bool MayPack(object data, int actor, bool colonies, Thing thing)
        {
            return May(thing) && (!colonies ||
                ((IEnumerable<Thing>)descendants.Invoke(null, new object[] { thing })).All(May));

            bool May(Thing target) => Convert.ToInt32(mayControl.Invoke(null, new[] { data, actor, command, target })) == 0;
        }

        private static MethodInfo Method(Type type, string name, params Type[] args) =>
            AccessTools.DeclaredMethod(type, name, args) ?? throw new MissingMethodException(type.FullName, name);
        private static FieldInfo Field(Type type, string name) =>
            AccessTools.DeclaredField(type, name) ?? throw new MissingFieldException(type.FullName, name);
        private static PropertyInfo Property(Type type, string name) =>
            AccessTools.DeclaredProperty(type, name) ?? throw new MissingMemberException(type.FullName, name);
    }
}
