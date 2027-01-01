using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

public sealed class VehicleLayoutDef : Def
{
    public string vehicle;
    public List<string> rows;
    private Layout plan;
    internal Layout Plan
    {
        get
        {
            if (plan == null && !Layout.TryParse(rows, out plan))
                throw new InvalidOperationException("Unsafe floor plan " + defName);
            return plan;
        }
    }

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (var error in base.ConfigErrors()) yield return error;
        if (string.IsNullOrEmpty(vehicle) || defName != "AEVIF_" + vehicle || !Layout.TryParse(rows, out _))
            yield return "Invalid VIF floor plan or vehicle key";
    }
}

internal sealed class Layout
{
    internal int Width, Height;
    internal IntVec3 Door, Cab, Box;
    internal readonly List<IntVec3> Walls = new();
    internal IntVec3 DoorWall => Door.x == 1 ? Door + IntVec3.West : Door + IntVec3.South;
    // C marks the interaction tile. VIF draws the door on the adjacent wall. Custom plans may use a floor fixture.
    internal IntVec3 CabTarget => Cab.x == Width ? Cab + IntVec3.East : Cab;

    internal static bool TryParse(IReadOnlyList<string> rows, out Layout plan)
    {
        plan = null;
        if (rows == null || rows.Count is < 2 or > 64 || rows[0] == null || rows[0].Length is < 3 or > 64)
            return false;
        var shape = new Layout { Width = rows[0].Length, Height = rows.Count };
        var floor = new HashSet<IntVec3>();
        var markers = new HashSet<char>();
        for (int i = 0; i < shape.Height; i++)
        {
            if (rows[i]?.Length != shape.Width) return false;
            for (int x = 1; x <= shape.Width; x++)
            {
                var cell = new IntVec3(x, 0, shape.Height - i);
                char token = rows[i][x - 1];
                if (token == '#') { shape.Walls.Add(cell); continue; }
                if (token != '.' && !markers.Add(token)) return false;
                switch (token)
                {
                    case 'D' when x == 1 || cell.z == 1: shape.Door = cell; break;
                    case 'C' when x == shape.Width ||
                        // Like Map.Center, divide the full map size including both border tiles.
                        (x == (shape.Width + 2) / 2 && cell.z == (shape.Height + 2) / 2):
                        shape.Cab = cell;
                        break;
                    case 'B': shape.Box = cell; continue;
                    case '.': break;
                    default: return false;
                }
                floor.Add(cell);
            }
        }
        if (markers.Count != 3 || !floor.Remove(shape.Door)) return false;
        var directions = new[] { IntVec3.North, IntVec3.South, IntVec3.East, IntVec3.West };
        if (!directions.Any(delta => floor.Contains(shape.Box + delta) && shape.Box + delta != shape.Cab)) return false;
        var visit = new Queue<IntVec3>();
        visit.Enqueue(shape.Door);
        while (visit.Count > 0)
        {
            var cell = visit.Dequeue();
            foreach (var delta in directions)
                if (floor.Remove(cell + delta)) visit.Enqueue(cell + delta);
        }
        if (floor.Count != 0) return false;
        plan = shape;
        return true;
    }
}

internal static class Hull
{
    internal static VehicleLayoutDef Definition(Pawn vehicle) => vehicle?.def?.defName is string name ?
        DefDatabase<VehicleLayoutDef>.GetNamedSilentFail("AEVIF_" + name) : null;

    internal static bool HasInterior(Pawn vehicle) => Definition(vehicle) != null &&
        Bridge.Interior(vehicle) is { Disposed: false } map && Bridge.Vehicle(map) == vehicle;

    private static readonly MethodInfo Clone = AccessTools.Method(typeof(object), "MemberwiseClone");
    private static readonly Type Props = Bridge.Vif("RVwithPD.CompProperties_RVwitPD");
    private static readonly PropertyInfo Size = AccessTools.Property(Props, "MapSize");
    private static readonly FieldInfo ExitX = AccessTools.Field(Props, "exitX"), ExitZ = AccessTools.Field(Props, "exitZ"),
        CabX = AccessTools.Field(Props, "cabAccessX"), CabZ = AccessTools.Field(Props, "cabAccessZ");

    internal static CompProperties WithFixtures(CompProperties source, Layout plan)
    {
        var copy = (CompProperties)Clone.Invoke(source, null);
        ExitX.SetValue(copy, plan.DoorWall.x);
        ExitZ.SetValue(copy, plan.DoorWall.z);
        CabX.SetValue(copy, plan.CabTarget.x);
        CabZ.SetValue(copy, plan.CabTarget.z);
        return copy;
    }

    // Only the component on the spawning pawn receives temporary mount coordinates.
    // Other instances and the shared vehicle definition remain unchanged.
    internal sealed class Generation : IDisposable
    {
        private readonly ThingComp comp;
        private readonly CompProperties original;
        private readonly Layout plan;
        private readonly IDisposable scope;

        internal Generation(ThingComp component, IDisposable colonyScope)
        {
            comp = component;
            original = comp.props;
            scope = colonyScope;
            if (Definition(comp.parent as Pawn) is not { } def) return;
            var size = (IntVec3)Size.GetValue(original);
            if (size.x != def.Plan.Width || size.z != def.Plan.Height) return;
            plan = def.Plan;
            comp.props = WithFixtures(original, plan);
        }

        internal void Complete()
        {
            // VIF can defer initialization to a later long-event callback.
            if (comp.parent is not Pawn vehicle || !HasInterior(vehicle)) return;
            var map = Bridge.Interior(vehicle);
            if (plan == null)
            {
                Log.Warning("[MPCompat_VehicleInteriorFramework] Custom dimensions kept for " + vehicle.def.defName);
                AddBox(vehicle, map);
                return;
            }
            if (map.Size.x != plan.Width + 2 || map.Size.z != plan.Height + 2 || !CargoBox.CanPlace(map, plan.Box))
                throw new InvalidOperationException("Unexpected vehicle floor dimensions or obstructed cargo point");
            var wall = DefDatabase<ThingDef>.GetNamed("Furia_InteriorSpaceWall");
            var rim = IntVec3.Zero.GetEdifice(map);
            if (rim?.def != wall || rim.Stuff == null || plan.Walls.Any(cell =>
                cell.GetThingList(map).Any(t => GenSpawn.SpawningWipes(wall, t.def) || t is Pawn or Building || t.def.category == ThingCategory.Item)))
                throw new InvalidOperationException("Cannot safely install vehicle hull");
            foreach (var cell in plan.Walls)
            {
                GenSpawn.Spawn(ThingMaker.MakeThing(wall, rim.Stuff), cell, map);
                foreach (var area in map.areaManager.AllAreas.OfType<Area_Allowed>()) area[cell] = false;
            }
            CargoBox.Place(vehicle, map, plan.Box);
            if (!CargoBox.Present(map)) throw new InvalidOperationException("Cargo point unavailable");
        }

        public void Dispose()
        {
            comp.props = original;
            scope?.Dispose();
        }
    }

    // Legacy cabins keep their complete floor, contents, walls and doors.
    internal static bool AddBox(Pawn vehicle, Map map)
    {
        if (!Bridge.Host || !HasInterior(vehicle) || Bridge.Interior(vehicle) != map || CargoBox.Present(map)) return false;
        foreach (var cell in map.AllCells.OrderBy(c => c.DistanceToSquared(map.Center)))
        {
            if (!CargoBox.CanPlace(map, cell) ||
                !GenAdj.CardinalDirections.Any(dir => CargoBox.CanPlace(map, cell + dir))) continue;
            CargoBox.Place(vehicle, map, cell);
            return CargoBox.Present(map);
        }
        return false;
    }
}
