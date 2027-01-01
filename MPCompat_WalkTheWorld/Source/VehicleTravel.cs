using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_WalkTheWorld;

// Optional bindings only. RimWorld scans every assembly even when Vehicle Framework is absent.
internal sealed class VehicleTravel
{
    private static readonly Type vehicleType = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType("Vehicles.VehiclePawn", false)).FirstOrDefault(t => t != null);
    private static readonly Bindings api = Bind();
    internal static bool Available => api != null;
    internal static bool Is(Pawn pawn) => vehicleType?.IsInstanceOfType(pawn) == true;
    internal static bool Allowed(int count, TravelIntent intent) =>
        count == 1 && (intent == TravelIntent.Walk || SiteTravel.IsSite(intent));

    private sealed class Bindings
    {
        private static Type VF(string name) => vehicleType.Assembly.GetType("Vehicles." + name, true);
        private static MethodInfo Method(Type type, string name, params Type[] args) =>
            AccessTools.DeclaredMethod(type, name, args) ?? throw new MissingMethodException(type.FullName, name);
        private static PropertyInfo Property(Type type, string name) =>
            AccessTools.DeclaredProperty(type, name) ?? throw new MissingMemberException(type.FullName, name);
        private static FieldInfo Field(Type type, string name) =>
            AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name);

        internal readonly Type def = VF("VehicleDef");
        internal readonly Type caravan = VF("World.VehicleCaravan");
        internal readonly Type handler = VF("VehicleRoleHandler");
        internal readonly PropertyInfo drafted = Property(vehicleType, "Drafted");
        internal readonly PropertyInfo ready = Property(vehicleType, "CanMoveFinal");
        internal readonly PropertyInfo aboard = Property(vehicleType, "AllPawnsAboard");
        internal readonly PropertyInfo fuelComp = Property(vehicleType, "CompFueledTravel");
        internal readonly PropertyInfo fuel = Property(VF("CompFueledTravel"), "Fuel");
        internal readonly FieldInfo ignition = Field(vehicleType, "ignition");
        internal readonly MethodInfo start = Method(VF("VehicleIgnitionController"), "set_Drafted", typeof(bool));
        internal readonly MethodInfo angle = Method(vehicleType, "set_Angle", typeof(float));
        internal readonly MethodInfo owner = Method(VF("Ext_Vehicles"), "GetVehicle", typeof(Pawn));
        internal readonly FieldInfo land = Field(VF("VehicleDef"), "type");
        internal readonly FieldInfo canCaravan = Field(VF("VehicleDef"), "canCaravan");
        internal readonly MethodInfo rect = Method(VF("Ext_Vehicles"), "VehicleRect", VF("VehicleDef"),
            typeof(IntVec3), typeof(Rot4), typeof(bool));
        internal readonly MethodInfo adjust = Method(VF("Ext_Vehicles"), "AdjustPosition", VF("VehicleDef"),
            typeof(Rot4), typeof(IntVec3));
        internal readonly MethodInfo initialize = Method(VF("World.Ext_Caravan"), "EnsureMapInitialized", VF("VehicleDef"), typeof(Map));
        internal readonly MethodInfo positions = Method(VF("VehiclePositionManager").BaseType.Assembly
            .GetType("SmashTools.ComponentCache", true), "GetDetachedMapComponent", typeof(Map))
            .MakeGenericMethod(VF("VehiclePositionManager"));
        internal readonly MethodInfo claimed = Method(VF("VehiclePositionManager"), "PositionClaimed", typeof(IntVec3));
        internal readonly MethodInfo standable = Method(VF("GenGridVehicles"), "Standable",
            typeof(IntVec3), VF("VehicleDef"), typeof(Map));
        internal readonly MethodInfo passable = Method(VF("CaravanHelper"), "AllVehiclesPassableAt",
            typeof(List<>).MakeGenericType(VF("VehicleDef")), typeof(PlanetTile));
        internal readonly MethodInfo exit = Method(VF("CaravanHelper"), "ExitMapAndCreateVehicleCaravan",
            typeof(IEnumerable<Pawn>), typeof(Faction), typeof(PlanetTile), typeof(PlanetTile), typeof(PlanetTile), typeof(bool));
        internal readonly ConstructorInfo suspend = VF("World.VehicleCaravan+RecacheDisabler")
            .GetConstructor(new[] { VF("World.VehicleCaravan") }) ?? throw new MissingMethodException("Vehicle caravan recache guard");
    }

    private static Bindings Bind()
    {
        if (vehicleType == null) return null;
        try { return new Bindings(); }
        catch (Exception ex)
        {
            Log.Warning("[MPCompat_WalkTheWorld] Vehicle travel disabled. " + ex.GetBaseException().Message);
            return null;
        }
    }

    internal static bool Ground(Pawn pawn) => Available && Is(pawn) && api.def.IsInstanceOfType(pawn.def) &&
        pawn.def.rotatable && !pawn.def.randomizeRotationOnSpawn &&
        api.land.GetValue(pawn.def)?.ToString() == "Land" && api.canCaravan.GetValue(pawn.def) is true;

    internal static bool Driving(Pawn pawn) => Ground(pawn) &&
        api.ignition.GetValue(pawn) != null && api.drafted.GetValue(pawn) is true;

    internal static void Initialize(ThingDef def, Map map) =>
        api.initialize.Invoke(null, new object[] { def, map });

    internal static CellRect Rect(Pawn pawn, IntVec3 cell, Rot4 rot) =>
        (CellRect)api.rect.Invoke(null, new object[] { pawn.def, cell, rot, false });

    // VF's RegisterThingSpawned prefix adjusts the anchor for even-sized south/west spawns.
    internal static IntVec3 SpawnPosition(Pawn pawn, IntVec3 cell, Rot4 rot) =>
        (IntVec3)api.adjust.Invoke(null, new object[] { pawn.def, rot, cell });

    private readonly Pawn vehicle;
    private readonly Pawn[] crew;
    private readonly IThingHolder[] seats;
    internal readonly Pawn[] Members;

    private VehicleTravel(Pawn vehicle, Pawn[] crew)
    {
        this.vehicle = vehicle;
        this.crew = crew;
        seats = crew.Select(p => p.ParentHolder).ToArray();
        Members = new[] { vehicle }.Concat(crew).ToArray();
    }

    private static bool Ready(Pawn pawn)
    {
        if (!Driving(pawn) || api.ready.GetValue(pawn) is not true || pawn.carryTracker?.CarriedThing != null)
            return false;
        object comp = api.fuelComp.GetValue(pawn);
        return comp == null || api.fuel.GetValue(comp) is float fuel && fuel > 0;
    }

    private static Pawn[] Occupants(Pawn pawn) =>
        ((List<Pawn>)api.aboard.GetValue(pawn))?.OrderBy(p => p.thingIDNumber).ToArray();

    internal static VehicleTravel Capture(Pawn pawn)
    {
        if (!Ready(pawn)) return null;
        var crew = Occupants(pawn);
        if (crew == null || crew.Length == 0 || !HostTravel.ValidIds(crew.Select(p => p.thingIDNumber).ToArray()))
            return null;
        var trip = new VehicleTravel(pawn, crew);
        return trip.SameSeats() ? trip : null;
    }

    // Only the vehicle leaves the map. Crew stay in their handlers and cargo stays in inventory.
    private bool SameSeats()
    {
        var current = Occupants(vehicle);
        if (current == null || current.Length != crew.Length) return false;
        for (int i = 0; i < crew.Length; i++)
        {
            Pawn p = crew[i];
            if (!ReferenceEquals(current[i], p) || p.Spawned || p.Dead || p.Faction != vehicle.Faction || p.carryTracker?.CarriedThing != null ||
                !api.handler.IsInstanceOfType(seats[i]) || !ReferenceEquals(seats[i], p.ParentHolder) ||
                api.owner.Invoke(null, new object[] { p }) != vehicle) return false;
        }
        // Never allow a hidden passenger in cargo, a nested carrier or an unrecognised holder.
        return !ThingOwnerUtility.GetAllThingsRecursively(vehicle).OfType<Pawn>()
            .Any(p => !crew.Any(member => ReferenceEquals(member, p)));
    }

    internal bool StillTogether() => Ready(vehicle) && SameSeats();

    // VIF can veto Capture or StillTogether before VF checks the crew. Ask the same
    // optional host-side weight policy only on refusal, never to authorize travel.
    internal static int DepartureFailure(Pawn pawn)
    {
        var payload = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("MPCompat_VehicleInteriorFramework.Payload", false)).FirstOrDefault(t => t != null);
        var gate = payload == null ? null : AccessTools.DeclaredMethod(payload, "CanDepart", new[] { typeof(Pawn) });
        return gate?.IsStatic == true && gate.ReturnType == typeof(bool) &&
            gate.Invoke(null, new object[] { pawn }) is false ? -26 : -22;
    }

    // Let VF's native caravan entry patches place the vehicle on an objective map.
    internal Caravan ExitForSite(PlanetTile tile, Faction faction) =>
        (Caravan)api.exit.Invoke(null, new object[] { new[] { vehicle }, faction, tile, tile, PlanetTile.Invalid, false });

    internal bool InCaravan(Caravan caravan) => api.caravan.IsInstanceOfType(caravan) &&
        caravan.pawns.Count == 1 && caravan.pawns[0] == vehicle && !vehicle.Spawned && SameSeats();

    internal bool ArrivedAtSite(Map map, Faction faction) => vehicle.Spawned && vehicle.Map == map &&
        vehicle.Faction == faction && crew.All(p => p.Faction == faction && !p.Dead &&
            (p.Spawned ? p.Map == map : api.owner.Invoke(null, new object[] { p }) == vehicle));

    internal bool Passable(PlanetTile from, PlanetTile to)
    {
        var defs = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(api.def));
        defs.Add(vehicle.def);
        return api.passable.Invoke(null, new object[] { defs, from }) is true &&
               api.passable.Invoke(null, new object[] { defs, to }) is true;
    }

    internal static bool Fits(CellRect rect, IntVec3 size, Func<IntVec3,bool> blocked)
    {
        if (rect.minX < 0 || rect.minZ < 0 || rect.maxX >= size.x || rect.maxZ >= size.z) return false;
        foreach (var c in rect) if (blocked(c)) return false;
        return true;
    }

    // VF ignores vanilla's spawn callback for a vehicle caravan.
    private IntVec3 Landing(Map from, Map to, out Rot4 inward, out bool hasRoutes)
    {
        var border = Route.Arrival(vehicle.Position, from.Size, to.Size, out inward);
        hasRoutes = VehicleRoutes.Prepare(vehicle,to,true,out var connected);
        if (!hasRoutes) return IntVec3.Invalid;
        return ClearLanding(vehicle,to,border,inward,connected,false);
    }

    internal static IntVec3 ClearLanding(Pawn vehicle, Map to, IntVec3 border, Rot4 inward,
        Func<IntVec3,bool> connected, bool normalArrival)
    {
        var positions = api.positions.Invoke(null, new object[] { to });
        if (positions == null) return IntVec3.Invalid;
        // Nearby candidate footprints overlap. Cache only for this synchronous preflight.
        var cache = new Dictionary<IntVec3,bool>();
        bool Blocked(IntVec3 c)
        {
            if (cache.TryGetValue(c, out bool blocked)) return blocked;
            return cache[c] = (normalArrival && c.Fogged(to)) ||
                api.claimed.Invoke(positions, new object[] { c }) is not false ||
                api.standable.Invoke(null, new object[] { c, vehicle.def, to }) is not true ||
                c.ContainsStaticFire(to) || c.GetThingList(to).Any(t => t is Pawn or Building ||
                    t.def.category == ThingCategory.Item || GenSpawn.SpawningWipes(vehicle.def, t.def));
        }
        return SearchLanding(vehicle, to.Size, border, inward, Blocked, connected, normalArrival);
    }

    internal static IntVec3 SearchLanding(Pawn vehicle, IntVec3 size, IntVec3 border, Rot4 inward,
        Func<IntVec3,bool> blocked, Func<IntVec3,bool> connected, bool normalArrival)
    {
        const int radius = 14;
        var local = FindLanding(vehicle, size, inward, GenRadial.RadialCellsAround(border, radius, true),
            blocked, connected);
        if (local.IsValid || normalArrival) return local;

        // Walk arrivals have a known entry edge. A radial search at a corner spends
        // most of its budget outside the map. Sweep the approach on this side only.
        // On a 60x60 camp this covers the full edge. Bound work on large colonies.
        int depth = Math.Min(30, (inward.IsHorizontal ? size.x : size.z) / 2);
        var forward = inward.FacingCell;
        var along = inward.IsHorizontal ? IntVec3.North : IntVec3.East;
        IEnumerable<IntVec3> Approach()
        {
            for (int d = 0; d < depth; d++)
                for (int offset = -60; offset <= 60; offset++)
                {
                    if (d*d + offset*offset <= radius*radius) continue;
                    var c = border + forward*d + along*offset;
                    if ((uint)c.x < (uint)size.x && (uint)c.z < (uint)size.z) yield return c;
                }
        }
        return FindLanding(vehicle, size, inward, Approach().OrderBy(c => c.DistanceToSquared(border)),
            blocked, connected);
    }

    internal static IntVec3 FindLanding(Pawn vehicle, IntVec3 size, Rot4 inward,
        IEnumerable<IntVec3> candidates, Func<IntVec3,bool> blocked, Func<IntVec3,bool> reachable)
    {
        foreach (var c in candidates)
        {
            // Validate the requested location (VF can relocate a blocked spawn), the final
            // VF footprint and the rectangle GenSpawn would clear at the adjusted location.
            var actual = SpawnPosition(vehicle, c, inward);
            if (!reachable(actual)) continue;
            var body = Rect(vehicle, actual, inward);
            if (Route.TouchesStrip(body, size) || !Fits(body, size, blocked) ||
                !Fits(GenAdj.OccupiedRect(actual, inward, vehicle.def.size), size, blocked)) continue;
            if (actual != c && (!Fits(Rect(vehicle, c, inward), size, blocked) ||
                !Fits(GenAdj.OccupiedRect(c, inward, vehicle.def.size), size, blocked))) continue;
            return c;
        }
        return IntVec3.Invalid;
    }

    internal int Transfer(Map from, Map to, Faction faction)
    {
        var cell = Landing(from, to, out var rot, out var hasRoutes);
        if (!cell.IsValid)
        {
            Log.Message($"[MPCompat_WalkTheWorld] {vehicle.def.defName} landing refused on {to.Size.x}x{to.Size.z}, " +
                $"heading {rot.AsInt}, inland routes available: {hasRoutes}.");
            return hasRoutes ? -23 : -25;
        }
        var expected = SpawnPosition(vehicle, cell, rot);
        if (!StillTogether()) return DepartureFailure(vehicle);
        // Never schedule a path, pop a world menu or invoke a second transfer after a failed exit.
        Caravan caravan = (Caravan)api.exit.Invoke(null, new object[] {
            new[] { vehicle }, faction, from.Tile, from.Tile, PlanetTile.Invalid, false });
        if (caravan == null || !api.caravan.IsInstanceOfType(caravan) || !caravan.Spawned ||
            caravan.Faction != faction || caravan.pawns.Count != 1 || caravan.pawns[0] != vehicle ||
            vehicle.Spawned || !SameSeats()) return -7;
        using ((IDisposable)api.suspend.Invoke(new object[] { caravan }))
        {
            api.angle.Invoke(vehicle, new object[] { 0f });
            try { GenSpawn.Spawn(vehicle, cell, to, rot); }
            finally
            {
                if (!vehicle.Spawned && !vehicle.Destroyed && vehicle.ParentHolder == null)
                    caravan.AddPawn(vehicle, true);
            }
            if (!vehicle.Spawned) return caravan.pawns.Contains(vehicle) ? -16 : -7;
            api.start.Invoke(api.ignition.GetValue(vehicle), new object[] { true });
        }
        if (caravan.pawns.Count != 0) return -7;
        if (caravan.Spawned) caravan.Destroy();
        return vehicle.Map == to && vehicle.Position == expected && vehicle.Faction == faction && SameSeats()
            ? to.uniqueID : -7;
    }
}
