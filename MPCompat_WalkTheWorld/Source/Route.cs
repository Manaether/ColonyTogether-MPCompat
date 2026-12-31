using System;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_WalkTheWorld;

// Both seats derive a destination from current world geometry, never a camera
// position or a tile chosen solely by the requesting client.
internal static class Route
{
    internal const int MaxPawns = 8;

    internal static Direction8Way Edge(IntVec3 cell, IntVec3 size)
    {
        if (cell.x < 0 || cell.z < 0 || cell.x >= size.x || cell.z >= size.z ||
            (cell.x != 0 && cell.z != 0 && cell.x != size.x - 1 && cell.z != size.z - 1))
            return Direction8Way.Invalid;
        return Heading(cell, size);
    }

    internal const int VehicleEdgeWidth = 3;
    internal static bool TouchesStrip(CellRect body, IntVec3 size) =>
        body.minX >= 0 && body.minZ >= 0 && body.maxX < size.x && body.maxZ < size.z &&
        (body.minX < VehicleEdgeWidth || body.minZ < VehicleEdgeWidth ||
         body.maxX >= size.x - VehicleEdgeWidth || body.maxZ >= size.z - VehicleEdgeWidth);

    internal static Direction8Way Departure(Pawn pawn, Map map)
    {
        if (!VehicleTravel.Is(pawn)) return Edge(pawn.Position, map.Size);
        if (!VehicleTravel.Available || !TouchesStrip(VehicleTravel.Rect(pawn, pawn.Position, pawn.Rotation), map.Size))
            return Direction8Way.Invalid;
        return Heading(pawn.Position, map.Size);
    }

    private static Direction8Way Heading(IntVec3 cell, IntVec3 size)
    {
        double angle = Math.Atan2(cell.x - size.x / 2, cell.z - size.z / 2);
        return (Direction8Way)((int)Math.Floor(angle * 4 / Math.PI + 8.5) % 8);
    }

    // Keep the arrival on the opposite edge even when a small camp leads to a large home map.
    internal static IntVec3 Arrival(IntVec3 pos, IntVec3 from, IntVec3 to, out Rot4 inward)
    {
        int x = (int)Math.Round((from.x - 1 - pos.x) * (to.x - 1d) / Math.Max(1, from.x - 1));
        int z = (int)Math.Round((from.z - 1 - pos.z) * (to.z - 1d) / Math.Max(1, from.z - 1));
        if (Math.Min(pos.x, from.x - 1 - pos.x) < Math.Min(pos.z, from.z - 1 - pos.z))
        {
            bool west = pos.x < from.x / 2;
            inward = west ? Rot4.West : Rot4.East;
            x = west ? to.x - 1 : 0;
        }
        else
        {
            bool south = pos.z < from.z / 2;
            inward = south ? Rot4.South : Rot4.North;
            z = south ? to.z - 1 : 0;
        }
        return new IntVec3(x, 0, z);
    }

    // Hexes have fewer neighbours than compass directions. Match the requested
    // direction first, then one sector clockwise or counterclockwise, including north.
    internal static int Rank(Direction8Way wanted, Direction8Way actual)
    {
        if ((uint)actual > 7 || (uint)wanted > 7) return 3;
        return (((int)actual - (int)wanted + 8) % 8) switch { 0 => 0, 1 => 1, 7 => 2, _ => 3 };
    }

    internal static bool TryTarget(Map origin, Pawn[] pawns, out int targetTileId)
    {
        targetTileId = -1;
        if (origin == null || origin.IsPocketMap || !origin.Tile.Valid ||
            !origin.Tile.Layer.IsRootSurface || pawns == null || pawns.Length is < 1 or > MaxPawns)
            return false;
        Direction8Way heading = Direction8Way.Invalid;
        for (int i = 0; i < pawns.Length; i++)
        {
            var pawn = pawns[i];
            if (pawn == null || !pawn.Spawned || pawn.Map != origin || pawn.Dead || pawn.Downed ||
                pawn.Faction != pawns[0].Faction ||
                pawn.carryTracker?.CarriedThing is Pawn) return false;
            if (VehicleTravel.Is(pawn))
            {
                if (pawns.Length != 1 || !VehicleTravel.Driving(pawn)) return false;
            }
            else if (!pawn.Drafted || !pawn.IsColonistPlayerControlled) return false;
            for (int j = 0; j < i; j++)
                if (pawn.thingIDNumber == pawns[j].thingIDNumber) return false;
            var direction = Departure(pawn, origin);
            if (direction == Direction8Way.Invalid || (i != 0 && direction != heading)) return false;
            heading = direction;
        }

        int best = 3;
        var target = PlanetTile.Invalid;
        var grid = Find.WorldGrid;
        for (int i = 0; i < grid.GetTileNeighborCount(origin.Tile); i++)
        {
            var tile = grid.GetTileNeighbor(origin.Tile, i);
            if (!tile.Valid || tile.Layer != origin.Tile.Layer || tile == origin.Tile) continue;
            int rank = Rank(heading, grid.GetDirection8WayFromTo(origin.Tile, tile));
            if (rank >= best) continue;
            best = rank;
            target = tile;
        }
        if (!target.Valid || Find.World.Impassable(target) || target.Tile.PrimaryBiome == null ||
            target.Tile.PrimaryBiome == BiomeDefOf.Ocean || target.Tile.PrimaryBiome == BiomeDefOf.Lake)
            return false;
        targetTileId = target.tileId;
        return true;
    }
}
