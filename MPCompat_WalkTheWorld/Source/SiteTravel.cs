using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WalkTheWorld;

// A site is never an exploration tile. Only vanilla Site arrivals are supported here.
internal static class SiteTravel
{
    // Arrived queues unloaded sites outside the host action and its colony scope.
    // The synchronous vanilla body also carries CT's visitor and peaceful-site patches.
    private static readonly Action<CaravanArrivalAction_VisitSite, Caravan, Site> enterNow =
        AccessTools.DeclaredMethod(typeof(CaravanArrivalAction_VisitSite), "DoEnter", new[] { typeof(Caravan), typeof(Site) })
            ?.CreateDelegate<Action<CaravanArrivalAction_VisitSite, Caravan, Site>>();

    internal static bool IsSite(TravelIntent intent) =>
        intent is TravelIntent.VisitSite or TravelIntent.AttackSite or TravelIntent.EnterSite;

    private static Site Resolve(PlanetTile tile, Caravan except = null)
    {
        Site result = null;
        foreach (var obj in Find.WorldObjects.AllWorldObjects)
        {
            if (obj == except || obj.Tile != tile) continue;
            if (result != null || obj is not Site site || site.GetType() != typeof(Site) ||
                site.def == null || site.def != WorldObjectDefOf.Site || !site.Spawned || site.Destroyed ||
                site.Faction?.def?.isPlayer == true || site.parts is not { Count: > 0 } ||
                site.parts.Any(p => p?.def == null)) return null;
            result = site;
        }
        return result;
    }

    private static TravelIntent Intent(Site site) => site.HasMap ? TravelIntent.EnterSite :
        site.Faction != null && site.parts.Any(p => p.def.considerEnteringAsAttack)
            ? TravelIntent.AttackSite : TravelIntent.VisitSite;

    internal static VisitOffer? Offer(PlanetTile tile)
    {
        var site = Resolve(tile);
        if (site == null) return null;
        return new VisitOffer(site.ID, site.Faction?.loadID ?? -1, site.Label, site.Faction?.Name,
            false, false, false, SiteAction: Intent(site));
    }

    internal static bool SafeMap(Site site, Map map, Faction faction, object rules, int group)
    {
        if (site.GetType() != typeof(Site) || site.def == null || site.def != WorldObjectDefOf.Site ||
            site.Faction?.def?.isPlayer == true || !site.Spawned || map.Disposed || map.IsPocketMap ||
            map.Parent != site || site.Map != map || !Find.Maps.Contains(map) ||
            map.mapPawns.AllPawnsSpawned.Any(p => p.Faction?.def?.isPlayer == true && p.Faction != faction))
            return false;
        int? owner = HostTravel.ColonyOfMap(map, rules);
        return (owner == 0 || owner == group) && HostTravel.Unregistered(map, rules);
    }

    internal static bool Admitted(Site site, object rules, int group)
    {
        var loads = AccessTools.TypeByName("ColonyTogether.MmoMapLoads");
        if (AccessTools.DeclaredMethod(loads, "Loading", new[] { typeof(int) })
                ?.Invoke(null, new object[] { site.Tile.tileId }) is not false ||
            AccessTools.DeclaredMethod(loads, "OwnsPendingParent", new[] { typeof(WorldObject) })
                ?.Invoke(null, new object[] { site }) is not false) return false;
        var owner = AccessTools.DeclaredMethod(AccessTools.TypeByName("ColonyTogether.ColonyPeaceQuestSites"),
            "QuestOwner", new[] { rules.GetType(), typeof(MapParent) });
        if (owner?.Invoke(null, new object[] { rules, site }) is not int colony || (colony != 0 && colony != group))
            return false;

        // A shared or ambiguous objective can report owner zero. Check all linked live quests.
        var visible = AccessTools.DeclaredMethod(AccessTools.TypeByName("ColonyTogether.ColonyProgressionQuests"),
            "Visible", new[] { typeof(Quest), typeof(int) });
        foreach (var quest in Find.QuestManager.QuestsListForReading)
        {
            if (quest.Historical) continue;
            string prefix = "Quest" + quest.id + ".";
            if (site.questTags?.Any(t => t.StartsWith(prefix, StringComparison.Ordinal)) != true &&
                !quest.PartsListForReading.OfType<QuestPart_SpawnWorldObject>().Any(p => p.worldObject == site)) continue;
            if (visible?.Invoke(null, new object[] { quest, group }) is not true) return false;
        }
        return true;
    }

    internal static int Visit(PlanetTile tile, MountedParty party, VehicleTravel vehicle, Faction faction,
        int slot, object rules, int group, WorldObject origin, TravelIntent intent, int id, int factionId, Func<int> recheck)
    {
        var site = Resolve(tile);
        if (site == null || site.ID != id || site.ID <= 0 || (site.Faction?.loadID ?? -1) != factionId ||
            Intent(site) != intent || (intent != TravelIntent.EnterSite && enterNow == null)) return -24;
        var loaded = site.Map;
        int Validate(Caravan caravan = null)
        {
            if (Resolve(tile, caravan) != site || site.Map != loaded || Intent(site) != intent ||
                (site.Faction?.loadID ?? -1) != factionId || site.EnterCooldownBlocksEntering() ||
                LongEventHandler.AnyEventNowOrWaiting || Find.Maps.Any(m => m.Tile == tile && m != loaded) ||
                !Admitted(site, rules, group)) return -24;
            if (loaded == null) return 0;
            if (!SafeMap(site, loaded, faction, rules, group)) return -24;
            if (ArrivalGate.Blocked(loaded)) return -18;
            return ArrivalGate.Delayed(loaded, caravan ?? origin, true) ? -19 : 0;
        }

        int denial = Validate();
        if (denial == 0) denial = recheck();
        if (denial == 0) denial = Validate();
        if (denial != 0) return denial;

        using var messages = Multiplayer.MessagesFor(slot);
        try
        {
            Caravan caravan = vehicle != null ? vehicle.ExitForSite(tile, faction) :
                CaravanExitMapUtility.ExitMapAndCreateCaravan(party.Members, faction, tile, tile,
                    PlanetTile.Invalid, sendMessage: false);
            if (caravan == null || !caravan.Spawned || caravan.Faction != faction || caravan.Tile != tile ||
                caravan.pather.Moving || Validate(caravan) != 0) return -12;
            if (vehicle != null ? !vehicle.InCaravan(caravan) :
                caravan.PawnsListForReading.Count != party.Members.Length ||
                !party.Members.All(caravan.PawnsListForReading.Contains)) return -12;

            CaravanArrivalAction action = loaded == null ? new CaravanArrivalAction_VisitSite(site) :
                new CaravanArrivalAction_Enter(site);
            if (!action.StillValid(caravan, tile).Accepted) return -12;
            void Enter()
            {
                if (action is CaravanArrivalAction_VisitSite visit) enterNow(visit, caravan, site);
                else action.Arrived(caravan);
            }
            if (vehicle != null) Enter();
            else party.Enter(Enter);
            var map = site.Map;
            if (map == null || map.Parent != site || map.Tile != tile) return -12;
            return (vehicle?.ArrivedAtSite(map, faction) ?? party.Arrived(map, faction)) ? map.uniqueID : -12;
        }
        catch (Exception ex)
        {
            Log.Error("[MPCompat_WalkTheWorld] Check the party before retrying site entry: " + ex);
            return -12;
        }
    }
}
