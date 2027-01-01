using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

internal sealed partial class CargoUnload
{
    internal const int MaxStacks = 2048;
    private static string action;
    private static readonly FieldInfo Pending = AccessTools.Field(Bridge.Vf("Vehicles.VehiclePawn"), "cargoToLoad");

    internal static void Install()
    {
        if (Pending == null) throw new MissingFieldException("Vehicles.VehiclePawn.cargoToLoad");
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(CargoUnload), nameof(Confirm)), "cargo unload confirmation");
        Bridge.Require(Multiplayer.RegisterWindowRule(typeof(Prompt), "local"), "cargo unload prompt");
        action = Multiplayer.RegisterAction(typeof(CargoUnload), nameof(UnloadCargo), 1, ActionPolicy.CancelNullArguments);
        Bridge.Require(action, "unload vehicle contents");
    }

    internal static bool Parked(Pawn vehicle) => vehicle.Spawned && Retrofit.Stationary(vehicle) &&
        Pending.GetValue(vehicle) is not System.Collections.ICollection { Count: > 0 };

    // Only physical cabin and vehicle cargo. Never recurse into pawns, furniture or nested containers.
    internal static IEnumerable<Thing> Goods(Pawn vehicle, Map cabin)
    {
        foreach (Thing item in cabin.listerThings.AllThings)
            if (item.def.category == ThingCategory.Item && item.Spawned && item.Map == cabin && Eligible(item))
                yield return item;
        if (vehicle.inventory?.innerContainer is { } inventory)
            foreach (Thing item in inventory)
                if (!item.Spawned && item.holdingOwner == inventory && Eligible(item)) yield return item;
    }

    // One snapshot per request. A changed count must never turn a stale partial drop
    // into a second successful withdrawal of the same units.
    internal static bool ValidRequest(int[] rows)
    {
        if (rows == null || rows.Length == 0 || rows.Length > MaxStacks * 3 || rows.Length % 3 != 0) return false;
        var ids = new HashSet<int>();
        for (int i = 0; i < rows.Length; i += 3)
            if (rows[i] <= 0 || !ids.Add(rows[i]) || rows[i+2] <= 0 || rows[i+2] > rows[i+1]) return false;
        return true;
    }

    internal static int UnloadCargo(int outsideId, int mapId, int vehicleId, int boxId, int[] rows)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            MapGenerator.mapBeingGenerated != null || LongEventHandler.AnyEventNowOrWaiting || !ValidRequest(rows)) return -1;

        int sender = Multiplayer.CurrentPlayer;
        var map = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && m.IsPocketMap && !m.Disposed);
        if (map == null || Bridge.Vehicle(map) is not { Spawned: true } vehicle ||
            vehicle.thingIDNumber != vehicleId || vehicle.Map.uniqueID != outsideId ||
            Bridge.Interior(vehicle) != map || !Open(vehicle, map) ||
            !Bridge.Authorized(sender, vehicle, out int colony) ||
            !Bridge.MapAllowed(vehicle.Map, vehicle.Faction, colony)) return -1;
        using var scope = Multiplayer.ColonyScope(vehicle.Faction);
        if (vehicle.Faction != Faction.OfPlayer || !Parked(vehicle)) return -1;
        var boxes = Boxes(map).Take(2).ToArray();
        if (boxes.Length != 1 || boxes[0].thingIDNumber != boxId || boxes[0].Faction != vehicle.Faction) return -1;

        bool MayDrop(Thing stack) =>
            (stack.Faction == null || stack.Faction == vehicle.Faction) &&
            (!stack.Spawned || (stack.Map == map && stack.holdingOwner == map.spawnedThings &&
                !map.reservationManager.IsReserved(stack) && !map.physicalInteractionReservationManager.IsReserved(stack))) &&
            CanMove(sender, colony, stack);

        var goods = Goods(vehicle, map).ToDictionary(t => t.thingIDNumber);
        using var cells = OutsideCells(vehicle).GetEnumerator();
        var dirty = new HashSet<Thing> { vehicle, boxes[0] };
        try
        {
            return DropRows(rows, goods, MayDrop, (stack, count) =>
            {
                if (!cells.MoveNext()) return false;
                var cell = cells.Current;
                Thing dropped;
                if (stack.Spawned)
                    dropped = MoveOutside(stack, count, vehicle.Map, cell);
                else if (vehicle.inventory?.innerContainer is not { } inventory || stack.holdingOwner != inventory ||
                    !inventory.TryDrop(stack, cell, vehicle.Map, ThingPlaceMode.Direct, count, out dropped)) return false;
                if (dropped == null || !dropped.Spawned) return false;
                dirty.Add(stack);
                dirty.Add(dropped);
                dropped.SetForbidden(true, false);
                return true;
            });
        }
        finally
        {
            if (dirty.Count > 2) MarkDirty(dirty.ToArray());
        }
    }

    internal static int DropRows(int[] rows, Dictionary<int, Thing> goods, Func<Thing,bool> allowed, Func<Thing,int,bool> drop)
    {
        int done = 0;
        for (int i = 0; i < rows.Length; i += 3)
            if (goods.TryGetValue(rows[i], out var stack) && CurrentStackCount(rows[i+1], stack.stackCount) &&
                rows[i+2] <= stack.def.stackLimit && allowed(stack) && drop(stack, rows[i+2])) done++;
        return done;
    }

    internal static Thing MoveOutside(Thing stack, int count, Map outside, IntVec3 cell)
    {
        if (count == stack.stackCount)
        {
            Relocate(stack, cell, outside);
            return stack;
        }
        var part = stack.SplitOff(count);
        try
        {
            part.Position = cell;
            part.SpawnSetup(outside, false);
            return part;
        }
        catch
        {
            if (!part.Spawned && !part.Destroyed && part.holdingOwner == null)
                stack.TryAbsorbStack(part, respectStackLimit: false);
            throw;
        }
    }

    private static IEnumerable<IntVec3> OutsideCells(Pawn vehicle)
    {
        var map = vehicle.Map;
        var body = vehicle.OccupiedRect();
        // Expand only through open, connected cells. Never replace, merge or push anything.
        var seen = new HashSet<IntVec3>();
        var queue = new Queue<IntVec3>();
        void Visit(IntVec3 c)
        {
            if (!seen.Add(c) || body.Contains(c) || !c.InBounds(map) || c.OnEdge(map) || !c.Standable(map) ||
                c.Fogged(map) || c.ContainsStaticFire(map) || c.GetThingList(map).Any(t =>
                    t is Pawn or Building || t.def.IsBlueprint || t.def.IsFrame)) return;
            queue.Enqueue(c);
        }
        foreach (var c in body.EdgeCells)
            foreach (var dir in GenAdj.CardinalDirections) Visit(c + dir);
        for (int distance = 1; distance <= 8 && queue.Count > 0; distance++)
        {
            int remaining = queue.Count;
            while (remaining-- > 0)
            {
                var cell = queue.Dequeue();
                if (!cell.GetThingList(map).Any(t => t.def.category == ThingCategory.Item)) yield return cell;
                foreach (var dir in GenAdj.CardinalDirections) Visit(cell + dir);
            }
        }
    }
}
