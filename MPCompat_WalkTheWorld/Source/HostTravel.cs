using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WalkTheWorld;

internal static class HostTravel
{
    internal static bool ValidIds(int[] ids) =>
        ids is { Length: >= 1 and <= Route.MaxPawns } && ids.All(id => id > 0) && ids.Distinct().Count() == ids.Length;

    internal static bool Authorized(int colony, int owner, bool connected, bool spectator, bool permitted) =>
        connected && !spectator && permitted && colony > 0 && owner == colony;

    internal static bool AuthorizedShared(int colony, int owner, bool connected, bool spectator, bool permitted, bool? active) =>
        active == false && connected && !spectator && permitted && colony == 0 && owner == -1;

    internal static bool AllowedDestination(bool hasMap, bool ownHome, bool occupied, bool landmark) =>
        !occupied && (hasMap ? ownHome : !landmark);

    // In CT 0.63 an unassigned player and shared play both report group zero.
    // Only the host's actual SettlementData can distinguish the two.
    internal static object Rules() =>
        AccessTools.PropertyGetter(AccessTools.TypeByName("ColonyTogether.OwnershipContext"), "Data")?.Invoke(null, null);

    internal static bool OwnMap(Map map, Faction faction, object rules, int group)
    {
        if (map == null || map.Disposed || map.IsPocketMap || map.ParentFaction != faction ||
            map.Parent == null || !map.Parent.Spawned || map.Parent.Map != map) return false;
        if (!(map.Parent is Settlement && map.IsPlayerHome) &&
            !(map.Parent is Camp && map.Parent.def.defName == "ExplorationTile")) return false;
        if (group == 0) return faction == Faction.OfPlayer;
        return ColonyOfMap(map, rules) == group;
    }

    internal static int? ColonyOfMap(Map map, object rules)
    {
        var method = AccessTools.Method(AccessTools.TypeByName("ColonyTogether.ColonyFactions"), "ColonyOfMap",
            new[] { rules.GetType(), typeof(Map) });
        return method?.Invoke(null, new object[] { rules, map }) as int?;
    }

    // The caravan's native Walk This Tile action creates a factionless VisitCell.
    // Permit departure without claiming the map or making it a valid destination.
    private static bool NeutralExploration(Map map, object rules)
    {
        if (map.Disposed || map.IsPocketMap || map.Parent is not Camp camp ||
            camp.def?.defName != "ExplorationTile" || camp.def.canBePlayerHome ||
            camp.GetType().FullName != "WalkTheWorld.VisitCell" || camp.def.worldObjectClass != camp.GetType() ||
            camp.Faction != null || map.ParentFaction != null || !camp.Spawned || camp.Map != map ||
            ColonyOfMap(map, rules) != 0) return false;

        return Unregistered(map, rules);
    }

    internal static bool Unregistered(Map map, object rules)
    {
        // CT also returns zero for conflicting records and skips pending or retired sites.
        if (AccessTools.Field(rules.GetType(), "Sites")?.GetValue(rules) is not System.Collections.IEnumerable sites)
            return false;
        foreach (object site in sites)
            if (site == null || AccessTools.Field(site.GetType(), "MapId")?.GetValue(site) is not int id ||
                id == map.uniqueID) return false;
        return true;
    }

    // A raid map keeps its NPC faction, even after the settlement becomes ruins.
    // Never use this exception for destinations or to authorize another assault.
    private static bool OriginAllowed(Map map, Faction faction, object rules, int group, TravelIntent intent)
    {
        if (OwnMap(map, faction, rules, group)) return true;
        if ((intent == TravelIntent.Walk || SiteTravel.IsSite(intent)) && NeutralExploration(map, rules)) return true;
        if (intent != TravelIntent.Walk) return false;
        if (PlayerVisits.CanLeave(map, faction, rules, group)) return true;
        if (map.Parent is Site site) return SiteTravel.SafeMap(site, map, faction, rules, group);
        return !map.Disposed && !map.IsPocketMap &&
            map.Parent is Settlement or DestroyedSettlement && map.Parent.Spawned && map.Parent.Map == map &&
            map.ParentFaction?.def?.isPlayer == false &&
            !map.mapPawns.AllPawnsSpawned.Any(p => p.Faction?.def?.isPlayer == true && p.Faction != faction);
    }

    internal static bool CanMove(int slot, Pawn[] pawns, object rules, out int group)
    {
        group = -1;
        MpPlayer player = Multiplayer.Players.SingleOrDefault(p => p.Slot == slot);
        if (player == null || rules == null || Multiplayer.CurrentPlayer != slot ||
            AccessTools.PropertyGetter(rules.GetType(), "Active")?.Invoke(rules, null) is not bool active) return false;
        group = player.Colony;
        foreach (Pawn pawn in pawns)
        {
            if (pawn.Faction != pawns[0].Faction || pawn.Faction?.def.isPlayer != true)
                return false;
            int owner = Multiplayer.ThingColony(pawn);
            bool permitted = Multiplayer.ControlRefusal(slot, pawn) == "";
            if (!(active ? Authorized(group, owner, player.Connected, player.IsSpectator, permitted)
                         : AuthorizedShared(group, owner, player.Connected, player.IsSpectator, permitted, active))) return false;
        }
        return true;
    }

    private static bool HasPassengerOrHaul(Pawn[] pawns) => pawns.Any(p =>
        p.carryTracker?.CarriedThing != null || ThingOwnerUtility.GetAllThingsRecursively(p).Any(t => t is Pawn));

    private static bool Destination(PlanetTile tile, Faction faction, object rules, int group, out Map map)
    {
        map = Find.Maps.SingleOrDefault(m => m.Tile == tile);
        MapParent parent = map?.Parent;
        bool occupied = Find.WorldObjects.AllWorldObjects.Any(o => o.Tile == tile && o != parent);
        return AllowedDestination(map != null, OwnMap(map, faction, rules, group), occupied, tile.Tile.Landmark != null);
    }

    internal static Map Generate(PlanetTile tile, Faction faction)
    {
        var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("ExplorationTile");
        if (def == null || !def.canHaveFaction || def.canBePlayerHome ||
            !typeof(Camp).IsAssignableFrom(def.worldObjectClass)) return null;
        object settings = null;
        try
        {
            var config = def.worldObjectClass.Assembly.GetType("WalkTheWorld.WalkTheWorldMod");
            if (config != null) settings = AccessTools.Field(config, "Settings")?.GetValue(null);
        }
        catch (FileNotFoundException ex) when (ex.FileName?.StartsWith("UnityEngine.", StringComparison.Ordinal) == true)
        {
            // Legacy 1.6 settings unavailable. Use the original default size.
        }
        int size = settings != null && AccessTools.Field(settings.GetType(), "mapSize")?.GetValue(settings) is int configured
            ? Math.Clamp(configured, 30, 200) : 60;
        var parent = (MapParent)WorldObjectMaker.MakeWorldObject(def);
        parent.Tile = tile;
        parent.SetFaction(faction);
        if (parent.Faction != faction) return null;
        // Set the owner before Game.AddMap so CT can attribute the new map and its clock.
        Find.WorldObjects.Add(parent);
        try
        {
            return Verse.MapGenerator.GenerateMap(new IntVec3(size, 1, size), parent, parent.MapGeneratorDef, parent.ExtraGenStepDefs);
        }
        finally
        {
            if (parent.Spawned && !parent.HasMap) parent.Destroy();
        }
    }

    // Mirror WTW's ten-cell arrival radius. Reserve distinct legal cells BEFORE despawning anyone.
    // The vanilla Edge overload can ignore its validator and ultimately pick a random cell.
    private static Dictionary<Pawn, IntVec3> Arrivals(Map from, Map to, Pawn[] pawns)
    {
        var result = new Dictionary<Pawn, IntVec3>();
        IntVec3 position = pawns[0].Position;
        int x = Math.Min(to.Size.x - 1, to.Size.x * (from.Size.x - position.x) / from.Size.x);
        int z = Math.Min(to.Size.z - 1, to.Size.z * (from.Size.z - position.z) / from.Size.z);
        IntVec3 center = new IntVec3(x, 0, z);
        foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 10f, true))
        {
            if (!cell.InBounds(to) || (cell.x > 2 && cell.x < to.Size.x - 3 && cell.z > 2 && cell.z < to.Size.z - 3))
                continue;
            Pawn pawn = pawns[result.Count];
            if (!cell.StandableBy(to, pawn) || cell.GetFirstPawn(to) != null || cell.ContainsStaticFire(to) ||
                !to.reachability.CanReachBiggestMapEdgeDistrict(cell)) continue;
            result.Add(pawn, cell);
            if (result.Count == pawns.Length) return result;
        }
        return null;
    }

    internal static int Execute(Map origin, int targetTileId, int[] ids, TravelIntent intent,
        int settlementId, int factionId)
    {
        if (origin == null || origin.Disposed || !ValidIds(ids) || targetTileId < 0) return -1;
        int failure = -8;
        try
        {
            int slot = Multiplayer.CurrentPlayer;
            Pawn[] pawns = ids.Select(id => origin.mapPawns.AllPawnsSpawned.SingleOrDefault(p => p.thingIDNumber == id)).ToArray();
            if (pawns.Any(p => p == null || !p.Spawned || p.Map != origin)) return -1;
            object rules = Rules();
            if (!CanMove(slot, pawns, rules, out int group)) return -2;
            Faction faction = pawns[0].Faction;
            using var scope = Multiplayer.ColonyScope(faction);
            if (Faction.OfPlayer != faction) return -2;
            bool driving = pawns.Any(VehicleTravel.Is);
            if (driving && !VehicleTravel.Allowed(pawns.Length, intent)) return -21;
            if (!driving && HasPassengerOrHaul(pawns)) return -15;
            if (!OriginAllowed(origin, faction, rules, group, intent)) return -13;
            if (!Route.TryTarget(origin, pawns, out int expected) || expected != targetTileId) return -3;
            PlanetTile tile = expected;
            var vehicle = driving ? VehicleTravel.Capture(pawns[0]) : null;
            var party = driving ? null : MountedParty.Capture(pawns, origin);
            if (driving && vehicle == null) return VehicleTravel.DepartureFailure(pawns[0]);
            if (!driving && party == null) return -17;
            var members = vehicle?.Members ?? party.Members;
            if (members.Length != pawns.Length &&
                (!CanMove(slot, members, rules, out int expandedGroup) || expandedGroup != group)) return -2;
            if (driving && !vehicle.Passable(origin.Tile, tile)) return -27;
            if (!driving && members.Length != pawns.Length && HasPassengerOrHaul(members)) return -15;
            int Recheck()
            {
                if (!ReferenceEquals(rules, Rules()) || !CanMove(slot, members, rules, out int currentGroup) ||
                    currentGroup != group || faction != pawns[0].Faction || Faction.OfPlayer != faction) return -2;
                if (!driving && HasPassengerOrHaul(members)) return -15;
                if (!OriginAllowed(origin, faction, rules, group, intent)) return -13;
                if (!Route.TryTarget(origin, pawns, out int current) || current != targetTileId) return -3;
                if (driving)
                {
                    if (!vehicle.StillTogether()) return VehicleTravel.DepartureFailure(pawns[0]);
                    return vehicle.Passable(origin.Tile, tile) ? 0 : -27;
                }
                return party.StillTogether(origin) ? 0 : -17;
            }
            if (SiteTravel.IsSite(intent))
                return SiteTravel.Visit(tile, party, vehicle, faction, slot, rules, group, origin.Parent,
                    intent, settlementId, factionId, Recheck);
            if (intent is not (TravelIntent.Walk or TravelIntent.VisitAlly))
                return SettlementTravel.Visit(tile, party, faction, slot, intent, settlementId, factionId, Recheck);
            bool visit = intent == TravelIntent.VisitAlly;
            bool ResolveTarget(out Map result) => visit
                ? PlayerVisits.Destination(tile, faction, rules, group, settlementId, factionId, out result)
                : Destination(tile, faction, rules, group, out result);
            if (!ResolveTarget(out Map target) || (visit && target == null)) return visit ? -14 : -4;
            if (target == null)
            {
                failure = -5;
                target = Generate(tile, faction);
                if (target == null) return -5;
            }

            failure = -8;
            int denied = Recheck();
            if (denied != 0) return denied;
            if (!ResolveTarget(out Map checkedMap) || target != checkedMap) return visit ? -14 : -4;
            if (ArrivalGate.Blocked(target)) return -18;
            if (ArrivalGate.Delayed(target, visit || driving ? origin.Parent : target.Parent, visit || driving)) return -19;
            if (driving)
            {
                failure = -7;
                return vehicle.Transfer(origin, target, faction);
            }
            var cells = Arrivals(origin, target, party.Members);
            if (cells == null) return -6;

            // Invalid destination suppresses the vanilla automatic world-menu action.
            // A failed entry must never trigger a second exit or a duplicate pawn spawn.
            failure = -7;
            Caravan caravan = CaravanExitMapUtility.ExitMapAndCreateCaravan(party.Members, faction, origin.Tile,
                origin.Tile, PlanetTile.Invalid, sendMessage: false);
            if (caravan == null || caravan.Faction != faction || caravan.PawnsListForReading.Count != party.Members.Length ||
                !caravan.PawnsListForReading.All(cells.ContainsKey)) return -7;
            party.Enter(() => CaravanEnterMapUtility.Enter(caravan, target, p => cells[p],
                CaravanDropInventoryMode.DoNotDrop, draftColonists: true));
            if (party.Arrived(target, faction)) return target.uniqueID;
            // A frozen destination can leave the entire caravan on the world map.
            return caravan.Spawned && caravan.PawnsListForReading.Count == party.Members.Length &&
                caravan.PawnsListForReading.All(cells.ContainsKey) ? -16 : -7;
        }
        catch (Exception ex)
        {
            Log.Error($"[MPCompat_WalkTheWorld] Host travel failed ({failure}): {ex}");
            return failure;
        }
    }
}
