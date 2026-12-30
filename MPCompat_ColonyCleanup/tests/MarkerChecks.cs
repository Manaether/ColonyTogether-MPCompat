using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ColonyCleanup;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class MarkerChecks
{
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    internal static void Run(Assembly core, Action<bool, string> check)
    {
        var marker = Empty<AbandonedSettlement>();
        var def = new WorldObjectDef { defName = "AbandonedSettlement", worldObjectClass = typeof(AbandonedSettlement) };
        WorldObjectDefOf.AbandonedSettlement = marker.def = def;
        marker.ID = 100;
        marker.creationGameTicks = 400;
        var faction = Empty<Faction>();
        faction.def = new FactionDef { isPlayer = true };
        faction.loadID = 23;
        void Set(WorldObject o, string field, object value) => AccessTools.Field(typeof(WorldObject), field).SetValue(o, value);
        Set(marker, "tile", new PlanetTile(1200));
        Set(marker, "factionInt", faction);
        Set(marker, "comps", new List<WorldObjectComp>());
        var other = Empty<Settlement>();
        Set(other, "tile", new PlanetTile(23));
        other.ID = 101;
        var all = new List<WorldObject> { other, marker };
        var expected = new MarkerKey(100, 1200, 23, 400);
        WorldObject Resolve() => MarkerGuard.Resolve(all, expected);
        check(Resolve() == marker, "resolve the exact abandoned marker");
        check(MarkerGuard.Resolve(all, expected with { Tile = 7 }) == null, "stale tile");
        check(MarkerGuard.Resolve(all, expected with { Id = 101 }) == null, "ordinary settlement refused");
        check(MarkerGuard.Resolve(all, expected with { Faction = 28 }) == null, "changed owner");
        check(MarkerGuard.Resolve(all, expected with { Created = 401 }) == null, "replaced marker");
        Set(other, "tile", marker.Tile);
        check(Resolve() == null, "second object on tile");
        Set(other, "tile", new PlanetTile(23));
        other.ID = 100;
        check(Resolve() == null, "duplicate ID");
        other.ID = 101;
        marker.questTags = new() { "Quest4.map" };
        check(Resolve() == null, "quest-tagged marker");
        marker.questTags.Clear();
        faction.def.isPlayer = false;
        check(Resolve() == null, "non-player ruins");
        faction.def.isPlayer = true;
        marker.def = new WorldObjectDef { defName = "AbandonedSettlement" };
        check(Resolve() == null, "lookalike def");
        marker.def = def;
        Set(marker, "destroyed", true);
        check(Resolve() == null, "destroyed object");
        Set(marker, "destroyed", false);
        var caravan = Empty<Caravan>();
        Set(caravan, "tile", marker.Tile);
        all.Add(caravan);
        check(Resolve() == null, "caravan arrived after confirmation");
        all.Remove(caravan);
        check(Resolve() == marker, "cleared tile is eligible again");
        all.Remove(marker);
        check(Resolve() == null, "replay after deletion");

        MarkerGuard.Bind(core);
        var data = Activator.CreateInstance(core.GetType("ColonyTogether.SettlementData", true));
        var site = Activator.CreateInstance(core.GetType("ColonyTogether.SettlementRecord", true));
        var sites = (System.Collections.IList)AccessTools.Field(data.GetType(), "Sites").GetValue(data);
        check(!MarkerGuard.Reserved(data, 1200), "no active colony there");
        sites.Add(site);
        AccessTools.Field(site.GetType(), "Tile").SetValue(site, 1200);
        check(MarkerGuard.Reserved(data, 1200), "colony site reservation");
        AccessTools.Field(site.GetType(), "Retired").SetValue(site, true);
        check(!MarkerGuard.Reserved(data, 1200), "retired site cannot reserve a tile");
        check(MarkerGuard.Reserved(null, 1200), "missing authority refuses deletion");
    }
}
