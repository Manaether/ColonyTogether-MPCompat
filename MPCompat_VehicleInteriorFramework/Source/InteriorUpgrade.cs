using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

// A preview describes the existing objects. Only IDs cross the wire, and the
// host builds a new preview from its own map immediately before applying it.
internal sealed class InteriorUpgrade
{
    private static readonly Type Mount = Bridge.Vif("SimplePortalLib.IInteriorWallFixture");
    private static readonly Type Placement = Bridge.Vif("SimplePortalLib.InteriorFixtureMounting");
    private static readonly Type Connector = Bridge.Vif("RVwithPD.CompLinkedFueld");
    private static readonly PropertyInfo SeatLink = AccessTools.Property(Connector, "SeatLink");
    private static readonly PropertyInfo WallMounted = AccessTools.Property(Mount, "WallMounted");
    private static readonly PropertyInfo WallCell = AccessTools.Property(Mount, "MountedWallCell");
    private static readonly PropertyInfo WallStuff = AccessTools.Property(Mount, "ReplacedWallStuff");
    private static readonly PropertyInfo WallPaint = AccessTools.Property(Mount, "ReplacedWallPaint");
    private static readonly FieldInfo Drivers = AccessTools.Field(Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building"), "assignedDrivers");
    private static readonly MethodInfo CanMount = AccessTools.Method(Placement, "CanMountAt");
    private static readonly MethodInfo Prepare = AccessTools.Method(Placement, "PrepareTarget");
    private static readonly MethodInfo Rotation = AccessTools.Method(Placement, "RotationFor");

    internal static void VerifyBindings()
    {
        if (SeatLink == null || WallMounted == null || WallCell == null || WallStuff == null ||
            WallPaint == null || Drivers == null || CanMount == null || Prepare == null || Rotation == null)
            throw new MissingMemberException("VIF cab mounting");
    }

    private readonly Map map;
    private readonly Pawn vehicle;
    private readonly Building gate, cab;
    private readonly Building[] walls;
    private readonly Layout plan;
    internal bool MoveCab => plan.Walls.Count == 0;
    internal int Count => walls.Length;
    internal int[] Preview => new[] { gate.thingIDNumber, cab.thingIDNumber }
        .Concat(walls.Select(w => w.thingIDNumber)).ToArray();

    private InteriorUpgrade(Pawn vehicle, Map map, Layout plan, Building gate, Building cab, Building[] walls)
    {
        this.vehicle = vehicle;
        this.map = map;
        this.plan = plan;
        this.gate = gate;
        this.cab = cab;
        this.walls = walls;
    }

    internal static bool SamePreview(int[] current, int[] expected) =>
        expected != null && current.Length == expected.Length && current.SequenceEqual(expected);

    internal static bool MountedAt(Building fixture, IntVec3 cell) =>
        Mount.IsInstanceOfType(fixture) && (cell.IsValid ?
            WallMounted.GetValue(fixture) is true && (IntVec3)WallCell.GetValue(fixture) == cell :
            WallMounted.GetValue(fixture) is false);

    private static Building SingleFixture(Map map, string name)
    {
        var def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
        if (def == null) return null;
        var found = map.listerThings.ThingsOfDef(def);
        return found.Count == 1 && found[0] is Building { Spawned: true } b && b.Map == map ? b : null;
    }

    internal static InteriorUpgrade Inspect(Pawn vehicle, Map map)
    {
        if (map == null || map.Disposed || !map.IsPocketMap || !Hull.HasInterior(vehicle) ||
            Bridge.Interior(vehicle) != map || !CargoBox.Open(vehicle, map)) return null;
        var gate = SingleFixture(map, "SimplePortal_Square");
        var cab = SingleFixture(map, "Furia_RemoteSeat");
        if (gate == null || cab == null || gate.Faction != vehicle.Faction || cab.Faction != vehicle.Faction ||
            gate.AllComps.FirstOrDefault(Connector.IsInstanceOfType) is not { } link ||
            SeatLink.GetValue(link) != cab) return null;

        var hull = DefDatabase<ThingDef>.GetNamedSilentFail("Furia_InteriorSpaceWall");
        if (hull == null || IntVec3.Zero.GetEdifice(map) is not { } rim || rim.def != hull || rim.Stuff == null) return null;
        var cells = new HashSet<IntVec3>();
        foreach (var wall in map.listerThings.ThingsOfDef(hull))
            if (!wall.Position.OnEdge(map) && !cells.Add(wall.Position)) return null;
        var plan = LegacyLayouts.Match(vehicle.def.defName, map.Size, gate.Position, cab.Position, cells);
        if (plan == null || !MountedAt(gate, plan.DoorWall) ||
            !MountedAt(cab, plan.Walls.Count == 0 ? IntVec3.Invalid : plan.CabTarget)) return null;

        // Only the old 9x9 Goliath had a freestanding cab. Its target is a
        // single border segment. All other migrations leave the rim intact.
        var walls = plan.Walls.Count == 0
            ? new[] { new IntVec3(map.Size.x - 1, 0, cab.Position.z).GetEdifice(map) }
            : plan.Walls.Select(c => c.GetEdifice(map)).ToArray();
        if (walls.Any(w => w == null || w.def != hull || w.Stuff != rim.Stuff ||
            w.Faction != null && w.Faction != vehicle.Faction)) return null;
        return new InteriorUpgrade(vehicle, map, plan, gate, cab, walls);
    }

    // Building.DeSpawn can remove attached furniture. Check every affected
    // cell, including the destination and old cab, before changing anything.
    internal static bool Clear(Map map, IntVec3 cell, Building allowed)
    {
        if (map.reservationManager.IsReserved(cell) || map.physicalInteractionReservationManager.IsReserved(cell) ||
            cell.GetThingList(map).Any(t => t != allowed && t is not Filth)) return false;
        return allowed == null || (allowed.Spawned && allowed.Position == cell && allowed.Map == map &&
            !map.reservationManager.IsReserved(allowed) && !map.physicalInteractionReservationManager.IsReserved(allowed) &&
            GenConstruct.GetAttachedBuildings(allowed).Count == 0);
    }

    internal IntVec3 Obstruction()
    {
        foreach (var wall in walls)
            if (!Clear(map, wall.Position, wall)) return wall.Position;
        if (MoveCab)
        {
            if (!Clear(map, cab.Position, cab) || Drivers.GetValue(cab) is ICollection { Count: > 0 })
                return cab.Position;
            var target = walls[0].Position;
            var inside = target + IntVec3.West;
            if (!Clear(map, inside, null) || CanMount.Invoke(null, new object[] { cab, target, map }) is not true)
                return inside;
        }
        return IntVec3.Invalid;
    }

    internal bool Apply(Building linkedGate, int[] expected)
    {
        if (gate != linkedGate || !SamePreview(Preview, expected) || Obstruction().IsValid) return false;
        if (MoveCab) MoveCabToWall(map, cab, walls[0]);
        else RemovePartitions(map, walls, VehicleArea());
        CargoBox.MarkDirty(vehicle, gate, cab);
        return true;
    }

    // VIF initially names this area after the vehicle and fills the entire
    // floor. The old generator excluded factory walls from it. Leave renamed,
    // ambiguous or hand-edited areas alone.
    internal static bool OriginalArea(Layout plan, IEnumerable<IntVec3> cells) =>
        new HashSet<IntVec3>(cells).SetEquals(new CellRect(1, 1, plan.Width, plan.Height).Except(plan.Walls));

    private Area_Allowed VehicleArea()
    {
        var matches = map.areaManager.AllAreas.OfType<Area_Allowed>()
            .Where(a => a.Label == vehicle.LabelShort).Take(2).ToArray();
        return matches.Length == 1 && OriginalArea(plan, matches[0].ActiveCells) ? matches[0] : null;
    }

    internal static void RemovePartitions(Map map, Building[] walls, Area_Allowed area = null)
    {
        try
        {
            foreach (var wall in walls)
            {
                wall.DeSpawn();
                if (wall.Spawned) throw new InvalidOperationException("Vehicle partition remained in place");
            }
            if (area != null)
                foreach (var wall in walls) area[wall.Position] = true;
        }
        catch
        {
            foreach (var wall in walls)
                if (!wall.Spawned && !wall.Destroyed && wall.holdingOwner == null)
                    wall.SpawnSetup(map, false);
            if (area != null)
                foreach (var wall in walls) area[wall.Position] = false;
            throw;
        }
    }

    internal static void MoveCabToWall(Map map, Building cab, Building wall)
    {
        var target = wall.Position;
        var origin = cab.Position;
        var facing = cab.Rotation;
        var terrain = map.terrainGrid.TerrainAt(target);
        var paint = map.terrainGrid.ColorAt(target);
        try
        {
            cab.DeSpawn();
            if (cab.Spawned) throw new InvalidOperationException("Cab access could not be detached");
            Prepare.Invoke(null, new object[] { cab, target, map });
            if (wall.Spawned || !MountedAt(cab, target)) throw new InvalidOperationException("Cab mount unavailable");
            // Direct registration preserves the same linked building and
            // avoids GenSpawn's automatic removal of overlapping objects.
            cab.Position = target + IntVec3.West;
            cab.Rotation = (Rot4)Rotation.Invoke(null, new object[] { target, map });
            cab.SpawnSetup(map, false);
            if (!cab.Spawned || cab.Map != map || !MountedAt(cab, target))
                throw new InvalidOperationException("Cab access did not mount");
        }
        catch
        {
            // Prevent VIF from manufacturing a replacement wall on despawn.
            WallMounted.SetValue(cab, false);
            if (cab.Spawned && cab.Position != origin) cab.DeSpawn();
            WallCell.SetValue(cab, IntVec3.Invalid);
            WallStuff.SetValue(cab, null);
            WallPaint.SetValue(cab, null);
            if (!wall.Spawned)
            {
                if (map.terrainGrid.TerrainAt(target) != terrain) map.terrainGrid.SetTerrain(target, terrain);
                if (map.terrainGrid.ColorAt(target) != paint) map.terrainGrid.SetTerrainColor(target, paint);
                wall.SpawnSetup(map, false);
            }
            if (!cab.Spawned)
            {
                cab.Position = origin;
                cab.Rotation = facing;
                cab.SpawnSetup(map, false);
            }
            throw;
        }
    }
}
