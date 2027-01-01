using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_Spirits;

internal static class ColonyHomes
{
    private static ColonyTogetherBindings bindings;

    internal static void Bind(Assembly core)
    {
        bindings = null;
        if (core != null)
            bindings = new ColonyTogetherBindings(core);
    }

    internal static bool TryResolve(Faction faction, out int siteId, out Map home)
    {
        siteId = 0;
        home = null;
        if (bindings == null || faction?.def?.isPlayer != true ||
            !Multiplayer.InSession || !Multiplayer.IsHost ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive)
            return false;

        try
        {
            // Data comes from Bridge.Host. Rules can return a replica's SettlementMirror.
            object data = bindings.Data.Invoke(null, null);
            if (!TryFindSite(data, faction.loadID, out int foundSite, out int mapId) ||
                !TryFindHome(Find.Maps, mapId, out home))
                return false;

            siteId = foundSite;
            return true;
        }
        catch (Exception)
        {
            home = null;
            return false;
        }
    }

    // A site may exist while its map is unloaded. Never infer ownership from a pawn name.
    internal static bool HasSite(Faction faction,int site)
    {
        if(bindings==null || faction?.def?.isPlayer!=true || !Multiplayer.InSession || !Multiplayer.IsHost)
            return false;
        try
        {
            return TryFindSite(bindings.Data.Invoke(null,null),faction.loadID,out var id,out _) && site==id;
        }
        catch(Exception) { return false; }
    }

    internal static bool TryFindSite(object data, int factionId, out int siteId, out int mapId)
    {
        siteId = 0;
        mapId = -1;
        var current = bindings;
        if (factionId <= 0 || current == null || data == null ||
            !current.Active.DeclaringType.IsInstanceOfType(data) ||
            current.Active.Invoke(data, null) is not true ||
            current.Sites.GetValue(data) is not IEnumerable sites)
            return false;

        var ids = new HashSet<int>();
        object match = null;
        foreach (object row in sites)
        {
            if (row == null) return false;
            int id = (int)current.Id.GetValue(row);
            if (id > 0 && !ids.Add(id)) return false;
            if ((int)current.FactionId.GetValue(row) != factionId) continue;
            if (match != null || id <= 0 ||
                current.Founded.GetValue(row) is not true ||
                current.Pending.GetValue(row) is not false ||
                current.Retired.GetValue(row) is not false ||
                (int)current.MapId.GetValue(row) < 0)
                return false;
            match = row;
        }

        if (match == null) return false;
        siteId = (int)current.Id.GetValue(match);
        mapId = (int)current.MapId.GetValue(match);
        return true;
    }

    internal static bool TryFindHome(IEnumerable<Map> maps, int mapId, out Map home)
    {
        home = null;
        Map match = null;
        if (maps == null || mapId < 0) return false;
        foreach (Map map in maps)
        {
            if (map == null || map.uniqueID != mapId) continue;
            if (match != null) return false;
            match = map;
        }

        // CT assigns active colony records to shared homes as well. The parent
        // belongs to a player faction, which need not be the requested faction.
        // Map.IsPlayerHome can return different results inside CT faction scopes.
        if (match == null || match.Disposed || match.IsPocketMap ||
            match.Parent == null || !match.Parent.Spawned || match.Parent.Map != match ||
            match.Parent.def?.canBePlayerHome != true || match.ParentFaction?.def?.isPlayer != true)
            return false;

        home = match;
        return true;
    }

    private sealed class ColonyTogetherBindings
    {
        internal readonly MethodInfo Data, Active;
        internal readonly FieldInfo Sites, Id, FactionId, MapId, Founded, Pending, Retired;

        internal ColonyTogetherBindings(Assembly core)
        {
            Type Type(string name) => core.GetType("ColonyTogether." + name, throwOnError: true);
            FieldInfo Field(Type owner, string name, Type expected)
            {
                var field = AccessTools.DeclaredField(owner, name);
                return field?.FieldType == expected ? field : throw new MissingFieldException(owner.FullName, name);
            }

            var data = Type("SettlementData");
            var row = Type("SettlementRecord");
            Data = AccessTools.PropertyGetter(Type("OwnershipContext"), "Data");
            Active = AccessTools.PropertyGetter(data, "Active");
            if (Data?.ReturnType != data || !Data.IsStatic ||
                Active?.ReturnType != typeof(bool) || Active.IsStatic)
                throw new MissingMemberException("Unexpected ColonyTogether settlement registry");
            Sites = Field(data, "Sites", typeof(List<>).MakeGenericType(row));
            Id = Field(row, "Id", typeof(int));
            FactionId = Field(row, "FactionId", typeof(int));
            MapId = Field(row, "MapId", typeof(int));
            Founded = Field(row, "Founded", typeof(bool));
            Pending = Field(row, "Pending", typeof(bool));
            Retired = Field(row, "Retired", typeof(bool));
        }
    }
}
