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
        double angle = Math.Atan2(cell.x - size.x / 2, cell.z - size.z / 2);
        return (Direction8Way)((int)Math.Floor(angle * 4 / Math.PI + 8.5) % 8);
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
                !pawn.Drafted || !pawn.IsColonistPlayerControlled || pawn.Faction != pawns[0].Faction ||
                pawn.carryTracker?.CarriedThing is Pawn) return false;
            for (int j = 0; j < i; j++)
                if (pawn.thingIDNumber == pawns[j].thingIDNumber) return false;
            var direction = Edge(pawn.Position, origin.Size);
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
