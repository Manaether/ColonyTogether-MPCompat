using System.Collections;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_WalkTheWorld;

// CT scopes IsPlayerHome to the acting colony. A visitor's host must instead
// match a live settlement record, its parent faction and CT's map lookup.
internal static class PlayerVisits
{
    internal static bool RelationsAllow(object rules, Map map, Faction traveler, Faction resident, int group, bool entering)
    {
        if (group <= 0 || rules == null || traveler == resident || resident?.def?.isPlayer != true ||
            resident.defeated || traveler.HostileTo(resident) || resident.HostileTo(traveler)) return false;

        var type = rules.GetType();
        var factions = AccessTools.TypeByName("ColonyTogether.ColonyFactions");
        var colony = AccessTools.Method(factions, "ColonyOf", new[] { type, typeof(Faction) });
        if (colony?.Invoke(null, new object[] { rules, traveler }) is not int sender || sender != group ||
            colony.Invoke(null, new object[] { rules, resident }) is not int owner || owner <= 0 || owner == group ||
            AccessTools.Method(factions, "ColonyOfMap", new[] { type, typeof(Map) })
                ?.Invoke(null, new object[] { rules, map }) is not int site || site != owner) return false;

        // ColonyOfMap falls back to the faction even for an unregistered map.
        if (AccessTools.Field(type, "Sites")?.GetValue(rules) is not IEnumerable sites) return false;
        bool registered = false;
        foreach (object record in sites)
        {
            object Field(string name) => AccessTools.Field(record.GetType(), name)?.GetValue(record);
            if (Field("MapId") is not int id || id != map.uniqueID) continue;
            if (registered || Field("Pending") is not false || Field("Retired") is not false ||
                !Equals(Field("Id"), owner) || !Equals(Field("FactionId"), resident.loadID)) return false;
            registered = true;
        }

        var war = AccessTools.TypeByName("ColonyTogether.ColonyWar");
        object Relation(string name) => AccessTools.Method(war, name, new[] { type, typeof(int), typeof(int) })
            ?.Invoke(null, new object[] { rules, group, owner });
        // Allow a peaceful withdrawal even if the alliance ended during the visit.
        return registered && Relation("AtWar") is false && (!entering || Relation("Allied") is true);
    }

    private static bool ValidHome(Map map, Settlement home) =>
        map != null && !map.Disposed && !map.IsPocketMap && home.Spawned && home.Map == map &&
        map.Parent == home && home.def.canBePlayerHome && map.Tile.LayerDef.canFormCaravans;

    internal static bool CanLeave(Map map, Faction faction, object rules, int group) =>
        map.Parent is Settlement home && home.Faction?.def?.isPlayer == true && ValidHome(map, home) &&
        RelationsAllow(rules, map, faction, home.Faction, group, entering: false);

    internal static bool Destination(PlanetTile tile, Faction faction, object rules, int group,
        int settlementId, int factionId, out Map map)
    {
        map = null;
        if (SettlementTravel.SingleSettlement(tile) is not Settlement home || home.ID != settlementId ||
            home.Faction?.loadID != factionId || home.Faction.def?.isPlayer != true) return false;
        Map loaded = home.Map;
        if (!ValidHome(loaded, home) || loaded.Tile != tile || !Find.Maps.Contains(loaded) ||
            Find.Maps.Any(other => other != loaded && other.Tile == tile) || home.EnterCooldownBlocksEntering() ||
            !RelationsAllow(rules, loaded, faction, home.Faction, group, entering: true)) return false;
        map = loaded;
        return true;
    }
}
