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
            return -3;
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
        if (vehicles.Length == 0 || !vehicles.Any(pawn => Bridge.Interior(pawn) != null)) return -3;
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
        var existingCargo = new HashSet<Thing>();
        Track(CaravanFormingUtility.AllReachableColonyItems(origin, true, reform, false));
        Track(CaravanFormingUtility.AllSendablePawns(origin, true, reform, false, false, false, -1));
        foreach (Pawn vehicle in vehicles)
        {
            Track(new[] { vehicle });
            TrackInventory(vehicle);
            foreach (Pawn pawn in (IEnumerable)api.Aboard.GetValue(vehicle))
            {
                onboard.Add(pawn);
                Track(new[] { pawn });
                TrackInventory(pawn);
            }
            Map inside = Bridge.Interior(vehicle);
            if (inside == null) continue;
            object[] link = { vehicle, null };
            if (inside.Disposed || Bridge.Vehicle(inside) != vehicle ||
                api.OpenInterior.Invoke(null, link) is not true || !ReferenceEquals(link[1], inside)) return -3;
            foreach (Pawn pawn in inside.mapPawns.AllPawnsSpawned)
            {
                interiorResidents.Add(pawn);
                TrackInventory(pawn);
            }
            Track(CaravanFormingUtility.AllSendablePawns(inside, true, false, false, false, false, -1));
            var floor = inside.listerThings.AllThings.Where(thing => thing.Spawned && thing.def.category == ThingCategory.Item).ToArray();
            existingCargo.UnionWith(floor);
            Track(floor);
        }

        if (onboard.Concat(interiorResidents).Any(pawn => !Owned(pawn)) ||
            existingCargo.Any(thing => !api.Controls(sender, thing))) return -2;
        var rows = new List<TransferableOneWay>();
        var passengers = new List<Pawn>();
        for (int i = 0; i < manifest.Length;)
        {
            int amount = manifest[i++];
            int end = i + 1 + manifest[i];
            i++;
            var row = new TransferableOneWay();
            for (; i < end; i++)
            {
                if (!byId.TryGetValue(manifest[i], out Thing thing) || thing.Destroyed) return -3;
                if (thing is Pawn pawn)
                {
                    if (amount != 1 || end - i != 1 || row.things.Count != 0 ||
                        (api.Vehicle.IsInstanceOfType(pawn) && !vehicles.Contains(pawn))) return -3;
                    if (!Owned(pawn) || pawn.Dead || (pawn.InMentalState ||
                        CaravanFormingUtility.IsFormingCaravan(pawn))) return -2;
                    if (!api.Vehicle.IsInstanceOfType(pawn)) passengers.Add(pawn);
                }
                else
                {
                    if (thing.def.category != ThingCategory.Item) return -3;
                    if (!api.Controls(sender, thing) || (thing.Faction != null && thing.Faction != faction) || thing.IsForbidden(faction) ||
                        (inventoryOwners.TryGetValue(thing, out Pawn holder) && !Owned(holder)))
                        return -2;
                    if (row.things.Count > 0 && !TransferableUtility.TransferAsOne(row.things[0], thing, TransferAsOneMode.PodsOrCaravanPacking))
                        return -3;
                }
                row.things.Add(thing);
            }
            if (row.things.Sum(thing => (long)thing.stackCount) < amount) return -3;
            row.AdjustTo(amount);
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
                return -3;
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

        bool Owned(Pawn pawn) => pawn.Faction == faction && api.Controls(sender, pawn) &&
            Bridge.Authorized(sender, pawn, out int actual) && actual == colony;
        void Track(IEnumerable<Thing> things)
        {
            foreach (Thing thing in things)
                if (requested.Contains(thing.thingIDNumber))
                    byId.TryAdd(thing.thingIDNumber, thing);
        }
        void TrackInventory(Pawn pawn)
        {
            if (pawn.inventory == null) return;
            foreach (Thing thing in pawn.inventory.innerContainer)
            {
                existingCargo.Add(thing);
                if (!requested.Contains(thing.thingIDNumber)) continue;
                inventoryOwners.TryAdd(thing, pawn);
                byId.TryAdd(thing.thingIDNumber, thing);
            }
        }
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
