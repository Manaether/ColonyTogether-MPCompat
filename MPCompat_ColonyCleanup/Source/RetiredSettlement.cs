using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_ColonyCleanup;

// A retired colony can lose its map and tile in CT while a vanilla settlement remains.
// Never use a missing site tile as proof of ownership.
internal static class RetiredSettlement
{
    private static MethodInfo rules, data, loading, pendingParent;
    private static FieldInfo sites, members, id, faction, retired, pending, founded, map, tile, layer, name;
    private static readonly FieldInfo questEnded = AccessTools.Field(typeof(Quest), "ended");
    private static readonly FieldInfo questClean = AccessTools.Field(typeof(Quest), "cleanedUp");
    private static readonly FieldInfo savedPawns = AccessTools.Field(typeof(Settlement_TraderTracker), "tmpSavedPawns");

    internal static void Bind(Assembly core)
    {
        Type CT(string key) => core.GetType("ColonyTogether." + key, true);
        var record = CT("SettlementRecord");
        FieldInfo Field(string key, Type type)
        {
            var field = AccessTools.DeclaredField(record, key);
            return field?.FieldType == type ? field : throw new MissingFieldException(record.FullName, key);
        }
        rules = AccessTools.PropertyGetter(CT("OwnershipContext"), "Rules");
        data = AccessTools.PropertyGetter(CT("OwnershipContext"), "Data");
        loading = AccessTools.DeclaredMethod(CT("MmoMapLoads"), "Loading", new[] { typeof(int) });
        pendingParent = AccessTools.DeclaredMethod(CT("MmoMapLoads"), "OwnsPendingParent", new[] { typeof(WorldObject) });
        sites = AccessTools.DeclaredField(CT("SettlementData"), "Sites");
        members = AccessTools.DeclaredField(CT("SettlementData"), "Members");
        if (rules?.ReturnType != CT("SettlementData") || data?.ReturnType != rules.ReturnType ||
            loading?.ReturnType != typeof(bool) || pendingParent?.ReturnType != typeof(bool) ||
            sites?.FieldType != typeof(List<>).MakeGenericType(record) || questEnded?.FieldType != typeof(bool) ||
            questClean?.FieldType != typeof(bool) || savedPawns?.FieldType != typeof(List<Pawn>))
            throw new MissingMemberException("Unexpected retired settlement bindings");
        id = Field("Id", typeof(int));
        faction = Field("FactionId", typeof(int));
        retired = Field("Retired", typeof(bool));
        pending = Field("Pending", typeof(bool));
        founded = Field("Founded", typeof(bool));
        map = Field("MapId", typeof(int));
        tile = Field("Tile", typeof(int));
        layer = Field("Layer", typeof(int));
        name = Field("Name", typeof(string));
    }

    // Clients have a lobby colony number. Only the server's live membership table grants access.
    internal static bool OwnsCamp(int owner, int colony, int? sender)
    {
        var registry = (sender.HasValue ? data : rules).Invoke(null, null);
        if (owner <= 0 || registry == null || sites.GetValue(registry) is not IEnumerable rows) return false;
        if (sender is int slot && (members?.GetValue(registry) is not Dictionary<int, int> groups ||
            !groups.TryGetValue(slot, out colony))) return false;
        if (colony <= 0) return false;
        bool match = false;
        foreach (var row in rows)
        {
            if (row == null) return false;
            if ((int)id.GetValue(row) != colony && (int)faction.GetValue(row) != owner) continue;
            if (match || (int)id.GetValue(row) != colony || (int)faction.GetValue(row) != owner ||
                (bool)retired.GetValue(row) || (bool)pending.GetValue(row) || !(bool)founded.GetValue(row))
                return false;
            match = true;
        }
        return match;
    }

    private static bool IsVanilla(Settlement site) =>
        site?.GetType() == typeof(Settlement) && site.def != null && site.def == WorldObjectDefOf.Settlement &&
        site.Faction?.def?.isPlayer == true && site.Faction.loadID > 0 && !site.Destroyed &&
        site.Tile.Valid && site.Tile.Layer.IsRootSurface;

    private static bool Matches(Settlement site, object registry, bool authority)
    {
        if (registry == null || sites.GetValue(registry) is not IEnumerable rows) return false;
        object match = null;
        foreach (object row in rows)
        {
            if (row == null) return false;
            if ((int)faction.GetValue(row) != site.Faction.loadID) continue;
            // Another site sharing this faction makes a detached settlement ambiguous.
            if (match != null || (int)id.GetValue(row) <= 0 || !(bool)retired.GetValue(row) ||
                (bool)pending.GetValue(row) || !(bool)founded.GetValue(row) || (int)map.GetValue(row) != -1)
                return false;
            match = row;
        }
        if (match == null) return false;
        if (!authority) return true; // The guest mirror does not carry the original tile.
        int recordedTile = (int)tile.GetValue(match);
        int recordedLayer = (int)layer.GetValue(match);
        return (recordedTile == -1 || recordedTile == site.Tile.tileId) &&
            (recordedLayer == -1 || recordedLayer == site.Tile.Layer.LayerID) && site.HasName &&
            string.Equals((string)name.GetValue(match), site.Name, StringComparison.Ordinal);
    }

    internal static bool CanOffer(Settlement site)
    {
        try
        {
            return IsVanilla(site) && site.Spawned && !site.HasMap && Matches(site, rules.Invoke(null, null), false);
        }
        catch (Exception) { return false; }
    }

    private static bool EmptySite(Settlement site)
    {
        if (site.HasMap || site.previouslyGeneratedInhabitants is not { Count: 0 }) return false;
        if (site.trader != null && (site.trader.GetDirectlyHeldThings()?.Count > 0 ||
            savedPawns.GetValue(site.trader) is not List<Pawn> { Count: 0 })) return false;

        // Only allow known settlement components. Simple Warrants adds a request component
        // to every vanilla settlement, including player homes.
        if (site.AllComps == null) return false;
        foreach (var comp in site.AllComps)
        {
            var type = comp?.GetType();
            if (type == typeof(AbandonComp) || type == typeof(FormCaravanComp) ||
                type == typeof(TimedDetectionRaids) || type == typeof(EnterCooldownComp)) continue;
            if (type == typeof(TradeRequestComp))
            {
                var trade = (TradeRequestComp)comp;
                if (trade.expiration > 0 && trade.ActiveRequest) return false;
                continue;
            }
            if (type?.FullName == "SimpleWarrants.WarrantRequestComp" &&
                type.Assembly.GetName().Name == "SimpleWarrants" &&
                type.GetProperty("ActiveRequest")?.GetValue(comp) is false) continue;
            return false;
        }
        return true;
    }

    private static bool SafeTags(Settlement site, List<Quest> quests)
    {
        if (site.questTags == null) return true;
        foreach (string tag in site.questTags)
        {
            // RimWorld leaves QuestN.map on old homes. Only an exact, resolved tag
            // from a completed and fully cleaned quest may pass.
            var quest = quests.SingleOrDefault(q => tag == $"Quest{q.id}.map");
            if (quest == null || !quest.Historical || !(bool)questEnded.GetValue(quest) ||
                !(bool)questClean.GetValue(quest)) return false;
        }
        return true;
    }

    internal static bool MapPending(WorldObject marker) =>
        loading.Invoke(null, new object[] { marker.Tile.tileId }) is not false ||
        pendingParent.Invoke(null, new object[] { marker }) is not false;

    internal static Settlement FindRemovable(MarkerKey key)
    {
        if (key.Id <= 0 || key.Tile < 0 || key.Faction <= 0 || key.Created < 0) return null;
        var objects = Find.WorldObjects.AllWorldObjects;
        if (objects.SingleOrDefault(o => o.ID == key.Id) is not Settlement site ||
            !IsVanilla(site) || !site.Spawned || MarkerKey.From(site) != key) return null;

        var registry = data.Invoke(null, null);
        if (!Matches(site, registry, true) || MarkerGuard.Reserved(registry, key.Tile) ||
            MapPending(site) ||
            Find.Maps.Any(m => m.Tile == site.Tile || m.Parent == site) ||
            objects.Any(o => o != site && (o.Tile == site.Tile || (o is Settlement && o.Faction == site.Faction))) ||
            !EmptySite(site)) return null;

        var quests = Find.QuestManager.QuestsListForReading;
        return SafeTags(site, quests) && !MarkerGuard.ProtectedByQuest(site, quests) ? site : null;
    }
}
