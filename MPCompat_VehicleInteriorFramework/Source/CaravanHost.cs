using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace MPCompat_VehicleInteriorFramework;

internal static partial class CaravanBridge
{
    // A seated driver is held by a vehicle and fails Pawn.IsColonistPlayerControlled.
    // Use the same ownership rule as CT's native FormCaravan action.
    private static bool CanLead(Pawn pawn) => CaravanUtility.IsOwner(pawn, Faction.OfPlayer) && !pawn.Downed;

    internal static int Apply(Map origin, int[] route, int[] manifest, int[] seats)
    {
        if (!Startup.Ready || !Bridge.Host || applying || !UnityData.IsInMainThread || Scribe.mode != LoadSaveMode.Inactive ||
            origin == null || origin.Disposed || !ValidRows(manifest) || !ValidSeats(seats))
            return -7;
        applying = true;
        try
        {
            return ApplyOnHost(origin, route, manifest, seats, Multiplayer.CurrentPlayer);
        }
        catch (Exception ex)
        {
            Log.Error("[MPCompat_VehicleInteriorFramework] Host caravan command failed. " + ex.GetBaseException());
            return -1;
        }
        finally { applying = false; }
    }

    private static int ApplyOnHost(Map origin, int[] route, int[] manifest, int[] seats, int sender)
    {
        if (route?.Length != 7 || route[6] is < 0 or > 1 || !origin.Tile.Layer.IsRootSurface)
            return -4;
        bool reform = route[6] == 1;
        var requested = RequestedIds(manifest);
        var vehicles = origin.mapPawns.AllPawnsSpawned.Where(pawn => requested.Contains(pawn.thingIDNumber) &&
            api.Vehicle.IsInstanceOfType(pawn)).ToArray();
        if (vehicles.Length == 0 || !vehicles.Any(pawn => Bridge.Interior(pawn) != null)) return -8;
        if (!Bridge.Authorized(sender, vehicles[0], out int colony)) return -2;

        Faction faction = vehicles[0].Faction;
        using var scope = Multiplayer.ColonyScope(faction);
        if (Faction.OfPlayer != faction || !Bridge.MapAllowed(origin, faction, colony) ||
            !vehicles.All(Owned))
            return -2;

        var byId = new Dictionary<int, Thing>();
        var onboard = new HashSet<Pawn>();
        var interiorResidents = new HashSet<Pawn>();
        var inventoryOwners = new Dictionary<Thing, Pawn>();
        Track(CaravanFormingUtility.AllReachableColonyItems(origin, true, reform, false));
        var outside = CaravanFormingUtility.AllSendablePawns(origin, true, reform, false, false, false, -1);
        Track(outside);
        foreach (Pawn passenger in ReformPassengers(manifest, reform,
                     outside.Where(p => !api.Vehicle.IsInstanceOfType(p) && Dialog_FormCaravan.CanListInventorySeparately(p))))
            TrackOutsideInventory(passenger);
        foreach (Pawn vehicle in vehicles)
        {
            Track(new[] { vehicle });
            if (!ReadLoad(vehicle, out var cabin, out var seated, out var cargo)) return -8;
            onboard.UnionWith(seated);
            Track(seated);
            if (cabin != null)
            {
                interiorResidents.UnionWith(cabin.mapPawns.AllPawnsSpawned);
                Track(CaravanFormingUtility.AllSendablePawns(cabin, true, false, false, false, false, -1));
            }
            foreach (var stack in cargo)
            {
                if (!ControlsStack(sender, faction, stack)) return -2;
                if (!requested.Contains(stack.thingIDNumber)) continue;
                if (stack.ParentHolder is Pawn_InventoryTracker pocket)
                    inventoryOwners.TryAdd(stack, pocket.pawn);
                byId.TryAdd(stack.thingIDNumber, stack);
            }
        }

        if (onboard.Concat(interiorResidents).Any(pawn => !Owned(pawn))) return -2;
        var rows = new List<TransferableOneWay>();
        var passengers = new List<Pawn>();
        Func<Thing, bool> mayLoad = MayLoad;
        for (int i = 0; i < manifest.Length; i += 2 + manifest[i + 1])
        {
            int result = ResolveRow(manifest, i, byId, mayLoad, out var row);
            if (result != 1)
            {
                Log.Message($"[MPCompat_VehicleInteriorFramework] Caravan Send rejected row {rows.Count + 1} " +
                    $"(code {result}, requested {manifest[i]}, candidates {manifest[i + 1]}, available {row.things.Sum(t => (long)t.stackCount)}).");
                return result == UnavailableRow ? UnavailableRow - rows.Count : result;
            }
            if (row.AnyThing is Pawn pawn)
            {
                if (api.Vehicle.IsInstanceOfType(pawn) && !vehicles.Contains(pawn)) return -8;
                if (!Owned(pawn) || pawn.Dead || pawn.InMentalState || CaravanFormingUtility.IsFormingCaravan(pawn))
                    return -2;
                if (!api.Vehicle.IsInstanceOfType(pawn)) passengers.Add(pawn);
            }
            rows.Add(row);
        }

        if (passengers.Count == 0 || passengers.Count > MaxPawns ||
            !passengers.Any(CanLead) ||
            vehicles.Any(pawn => pawn.Dead || pawn.Downed || CaravanFormingUtility.IsFormingCaravan(pawn)))
            return -5;
        if (!Payload.ManifestFits(vehicles, rows)) return -6;
        if (!ValidateRoute(origin, vehicles, route, reform, out IntVec3 meet, out IntVec3 exit,
                out PlanetTile start, out PlanetTile destination))
            return -4;

        IList typedVehicles = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(api.Vehicle));
        foreach (Pawn pawn in vehicles) typedVehicles.Add(pawn);
        object scopedSeats = Activator.CreateInstance(api.Assignments.FieldType);
        var requestedSeats = passengers.ToDictionary(pawn => pawn.thingIDNumber);
        var selectedVehicles = vehicles.ToDictionary(pawn => pawn.thingIDNumber);
        for (int i = 0; i < seats.Length; i += 3)
        {
            if (!requestedSeats.TryGetValue(seats[i], out Pawn rider) ||
                !selectedVehicles.TryGetValue(seats[i + 1], out Pawn vehicle) ||
                api.Handlers.GetValue(vehicle) is not IList handlers || seats[i + 2] >= handlers.Count)
                return -9;
            object handler = handlers[seats[i + 2]];
            if (api.CanOperate.Invoke(handler, new object[] { rider }) is not true) return -5;
            object assignment = api.SeatConstructor.Invoke(new[] { (object)rider, handler });
            api.AssignSeat.Invoke(scopedSeats, new[] { assignment });
        }

        // VIF copies resolved seats into its LordJob. Keep the host's unrelated UI draft intact.
        object savedSeats = api.Assignments.GetValue(null);
        api.Assignments.SetValue(null, scopedSeats);
        try
        {
            IList resolved = (IList)api.ResolveSeats.Invoke(null,
                new object[] { typedVehicles, passengers, api.AllAssignments.GetValue(scopedSeats) is IDictionary ids ? ids.Values : null });
            if (resolved.Cast<object>().GroupBy(seat => api.SeatHandler.GetValue(seat)).Any(group =>
                group.Count() > (int)api.Slots.GetValue(api.Role.GetValue(group.Key))))
                return -5;
            if (api.Crew.Invoke(null, new object[] { typedVehicles, passengers }) is not true)
                return -5;
            api.Start.Invoke(null, new object[] { rows, typedVehicles, meet, exit, start, destination, reform });
            if (vehicles[0].GetLord()?.LordJob is not { } job || job.GetType() != api.Start.DeclaringType) return -1;
        }
        finally { api.Assignments.SetValue(null, savedSeats); }

        var touched = rows.SelectMany(row => row.things).Concat(onboard).Concat(interiorResidents).Distinct().ToList();
        try { api.Dirty.Invoke(null, new object[] { touched }); }
        catch (Exception ex)
        {
            Log.Warning("[MPCompat_VehicleInteriorFramework] Started packing but could not publish the immediate change journal. " +
                ex.GetBaseException().Message);
        }
        return 1;

        bool Owned(Pawn pawn) => ControlsCrew(sender, faction, colony, pawn);
        bool MayLoad(Thing thing) => api.Controls(sender, thing) &&
            (thing.Faction == null || thing.Faction == faction) && !thing.IsForbidden(faction) &&
            (!reform || thing.ParentHolder is not Pawn_InventoryTracker pocket || pocket.pawn.Map != origin ||
                api.Vehicle.IsInstanceOfType(pocket.pawn) || inventoryOwners.ContainsKey(thing)) &&
            (!inventoryOwners.TryGetValue(thing, out Pawn holder) || Owned(holder));
        void Track(IEnumerable<Thing> things)
        {
            foreach (Thing thing in things)
                if (requested.Contains(thing.thingIDNumber))
                    byId.TryAdd(thing.thingIDNumber, thing);
        }
        void TrackOutsideInventory(Pawn pawn)
        {
            if (pawn.inventory == null) return;
            foreach (Thing thing in pawn.inventory.innerContainer)
            {
                if (!requested.Contains(thing.thingIDNumber)) continue;
                inventoryOwners.TryAdd(thing, pawn);
                byId.TryAdd(thing.thingIDNumber, thing);
            }
        }
    }

    private static bool ControlsCrew(int sender, Faction faction, int colony, Pawn pawn) =>
        pawn != null && pawn.Faction == faction && api.Controls(sender, pawn) &&
        Bridge.Authorized(sender, pawn, out int actual) && actual == colony;

    private static bool ControlsStack(int sender, Faction faction, Thing item) =>
        (item.Faction == null || item.Faction == faction) && api.Controls(sender, item);

    private static bool ReadLoad(Pawn vehicle, out Map cabin, out IEnumerable<Pawn> seated, out IEnumerable<Thing> cargo)
    {
        cabin = Bridge.Interior(vehicle);
        seated = (IEnumerable<Pawn>)api.Aboard.GetValue(vehicle);
        cargo = Payload.Contents(vehicle);
        if (cabin == null) return true;
        object[] link = { vehicle, null };
        return !cabin.Disposed && Bridge.Vehicle(cabin) == vehicle &&
            api.OpenInterior.Invoke(null, link) is true && ReferenceEquals(link[1], cabin);
    }

    // RimWorld separately lists outside pawn inventory when reforming. Match
    // only exact passenger rows before looking up their selected cargo IDs.
    internal static IEnumerable<Pawn> ReformPassengers(int[] manifest, bool reform, IEnumerable<Pawn> sendable)
    {
        if (!reform) yield break;
        var selected = new HashSet<int>();
        for (int i = 0; i < manifest.Length; i += 2 + manifest[i + 1])
            if (manifest[i] == 1 && manifest[i + 1] == 1)
                selected.Add(manifest[i + 2]);
        foreach (Pawn pawn in sendable)
            if (selected.Contains(pawn.thingIDNumber))
                yield return pawn;
    }

    // ValidRows has already checked bounds and uniqueness. A cargo row lists
    // possible sources for ONE quantity, including stacks in unselected cabins.
    // Only the host's available, matching sources can satisfy that quantity.
    internal static int ResolveRow(int[] wire, int offset, Dictionary<int, Thing> byId,
        Func<Thing, bool> mayLoad, out TransferableOneWay row)
    {
        row = new TransferableOneWay();
        int amount = wire[offset], count = wire[offset + 1];
        long available = 0;
        bool denied = false;
        for (int i = offset + 2; i < offset + 2 + count; i++)
        {
            if (!byId.TryGetValue(wire[i], out var thing) || thing.Destroyed || thing.stackCount <= 0) continue;
            if (thing is Pawn)
            {
                if (count != 1 || amount != 1) return -3;
            }
            else
            {
                if (thing.def.category != ThingCategory.Item) return -3;
                if (!mayLoad(thing))
                {
                    denied = true;
                    continue;
                }
                if (row.things.Count > 0 && !TransferableUtility.TransferAsOne(row.things[0], thing,
                        TransferAsOneMode.PodsOrCaravanPacking)) return -3;
            }
            row.things.Add(thing);
            available += thing.stackCount;
        }
        if (available < amount) return denied ? -2 : UnavailableRow;
        row.AdjustTo(amount);
        return 1;
    }

    private static HashSet<int> RequestedIds(int[] manifest)
    {
        var requested = new HashSet<int>();
        for (int i = 0; i < manifest.Length;)
        {
            i++;
            int count = manifest[i++];
            int end = i + count;
            for (; i < end; i++) requested.Add(manifest[i]);
        }
        return requested;
    }

    private static bool ValidateRoute(Map origin, Pawn[] vehicles, int[] wire, bool reform, out IntVec3 meet,
        out IntVec3 exit, out PlanetTile start, out PlanetTile destination)
    {
        meet = new IntVec3(wire[0], 0, wire[1]);
        exit = new IntVec3(wire[2], 0, wire[3]);
        start = wire[4];
        destination = wire[5];
        if (wire[4] < 0 || wire[4] >= Find.WorldGrid.TilesCount || wire[5] >= Find.WorldGrid.TilesCount ||
            !start.Valid || !start.Layer.IsRootSurface || wire[5] < -1 ||
            (destination.Valid && !destination.Layer.IsRootSurface) ||
            (wire[5] >= 0 && !destination.Valid))
            return false;
        if (!api.WorldRoute(vehicles, start, destination)) return false;
        if (reform)
        {
            if (start != origin.Tile || origin.IsPlayerHome || origin.Parent?.GetComponent<FormCaravanComp>()?.CanReformNow() != true ||
                GenHostility.AnyHostileActiveThreatToPlayer(origin)) return false;
            meet = exit = vehicles[0].Position;
            return true;
        }
        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(origin.Tile, neighbors);
        if (!neighbors.Contains(start) || !destination.Valid || !meet.InBounds(origin) || !exit.InBounds(origin)) return false;
        int edgeDistance = Math.Min(Math.Min(exit.x, exit.z),
            Math.Min(origin.Size.x - 1 - exit.x, origin.Size.z - 1 - exit.z));
        LocalTargetInfo localExit = exit;
        return edgeDistance <= 12 && vehicles.All(vehicle => api.MapRoute.Invoke(null,
            new object[] { vehicle, localExit, PathEndMode.Touch, Danger.Deadly, TraverseMode.ByPawn }) is true);
    }
}
