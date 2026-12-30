using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_ColonyCleanup;

// Capture identity, not a world object reference. Re-resolve on the host after confirmation.
internal readonly record struct MarkerKey(int Id, int Tile, int Faction, int Created)
{
    internal static MarkerKey From(WorldObject o) =>
        new(o.ID, o.Tile.tileId, o.Faction?.loadID ?? -1, o.creationGameTicks);
}

internal static class MarkerGuard
{
    private static MethodInfo data;
    private static FieldInfo sites, retired, siteTile;

    internal static void Bind(Assembly core)
    {
        Type CT(string type) => core.GetType("ColonyTogether." + type, true);
        data = AccessTools.PropertyGetter(CT("OwnershipContext"), "Data");
        sites = AccessTools.DeclaredField(CT("SettlementData"), "Sites");
        retired = AccessTools.DeclaredField(CT("SettlementRecord"), "Retired");
        siteTile = AccessTools.DeclaredField(CT("SettlementRecord"), "Tile");
        if (data?.ReturnType != CT("SettlementData") || sites == null ||
            retired?.FieldType != typeof(bool) || siteTile?.FieldType != typeof(int))
            throw new MissingMemberException("Unexpected colony site data");
    }

    internal static bool Reserved(object rules, int tile)
    {
        if (rules == null || sites.GetValue(rules) is not IEnumerable list) return true;
        foreach (object site in list)
            if (site == null || (retired.GetValue(site) is not true && (int)siteTile.GetValue(site) == tile))
                return true;
        return false;
    }

    internal static bool VanillaMarker(WorldObject o) =>
        o?.GetType() == typeof(AbandonedSettlement) && !o.Destroyed &&
        o.def != null && o.def == WorldObjectDefOf.AbandonedSettlement &&
        o.Faction?.def?.isPlayer == true && o.Tile.Valid;

    internal static AbandonedSettlement Resolve(List<WorldObject> objects, MarkerKey key)
    {
        if (key.Id <= 0 || key.Tile < 0 || key.Faction < 0 || key.Created < 0) return null;
        AbandonedSettlement found = null;
        foreach (var obj in objects)
        {
            if (obj.ID != key.Id)
            {
                // Refuse the entire operation if anything else arrived, even a caravan.
                if (obj.Tile == new PlanetTile(key.Tile)) return null;
                continue;
            }
            if (found != null || !VanillaMarker(obj) || MarkerKey.From(obj) != key ||
                obj.questTags?.Count > 0 || obj.AllComps is not { Count: 0 }) return null;
            found = (AbandonedSettlement)obj;
        }
        return found;
    }

    internal static bool ProtectedByQuest(AbandonedSettlement marker, IEnumerable<Quest> quests)
    {
        foreach (Quest quest in quests)
        {
            if (quest.Historical) continue;
            if (quest.QuestLookTargets.Any(Target) || quest.QuestSelectTargets.Any(Target)) return true;
        }
        return false;

        bool Target(GlobalTargetInfo t) => t.WorldObject == marker || t.Tile == marker.Tile;
    }

    internal static AbandonedSettlement FindRemovable(MarkerKey key)
    {
        var marker = Resolve(Find.WorldObjects.AllWorldObjects, key);
        if (marker == null || !marker.Spawned || !marker.Tile.Layer.IsRootSurface ||
            Find.Maps.Any(map => map.Tile == marker.Tile) || Reserved(data.Invoke(null, null), key.Tile) ||
            ProtectedByQuest(marker, Find.QuestManager.QuestsListForReading)) return null;
        return marker;
    }
}
