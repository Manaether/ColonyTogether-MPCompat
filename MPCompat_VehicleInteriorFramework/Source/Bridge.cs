using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

[assembly: InternalsVisibleTo("Probe")]
[assembly: AssemblyVersion("0.4.2.0")]

namespace MPCompat_VehicleInteriorFramework;

internal static class Bridge
{
    internal static bool Active => Multiplayer.Available && Multiplayer.InSession;
    internal static bool Host => Active && Multiplayer.IsHost;

    internal static Assembly Assembly(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Single(a => a.GetName().Name == name);
    internal static Type Ct(string name) => Assembly("ColonyTogether.Prototype").GetType("ColonyTogether." + name, true);
    internal static Type Vf(string name) => Assembly("Vehicles").GetType(name, true);
    internal static Type Vif(string name) => Assembly("VehicleInteriorFramework").GetType(name, true);

    internal static void Require(string result, string operation)
    {
        if (string.IsNullOrWhiteSpace(result) || result.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("CT refused " + operation + " " + result);
    }

    private static class Links
    {
        internal static readonly Type Component = Vif("RVwithPD.CompRVwithPD");
        internal static readonly Type Pocket = Vif("RVwithPD.InteriorSpaceMapComponent");
        internal static readonly FieldInfo Map = AccessTools.Field(Component, "interiorSpaceMap");
        internal static readonly FieldInfo Owner = AccessTools.Field(Pocket, "ownerThing");
    }

    internal static ThingComp Component(Pawn pawn) => pawn?.AllComps?.FirstOrDefault(Links.Component.IsInstanceOfType);
    internal static Map Interior(Pawn pawn) => Component(pawn) is { } comp ? Links.Map.GetValue(comp) as Map : null;
    internal static Pawn Vehicle(Map map) => map?.components?.FirstOrDefault(Links.Pocket.IsInstanceOfType)
        is { } comp ? Links.Owner.GetValue(comp) as Pawn : null;

    private static class Registry
    {
        internal static readonly PropertyInfo Data = AccessTools.Property(Ct("OwnershipContext"), "Data");
        internal static readonly PropertyInfo Rules = AccessTools.Property(Ct("OwnershipContext"), "Rules");
        internal static readonly FieldInfo Sites = AccessTools.Field(Ct("SettlementData"), "Sites");
        internal static readonly FieldInfo Members = AccessTools.Field(Ct("SettlementData"), "Members");
        internal static readonly FieldInfo FactionId = AccessTools.Field(Ct("SettlementRecord"), "FactionId");
        internal static readonly FieldInfo Id = AccessTools.Field(Ct("SettlementRecord"), "Id");
        internal static readonly FieldInfo MapId = AccessTools.Field(Ct("SettlementRecord"), "MapId");
        internal static readonly FieldInfo Retired = AccessTools.Field(Ct("SettlementRecord"), "Retired");
        internal static readonly FieldInfo Pending = AccessTools.Field(Ct("SettlementRecord"), "Pending");
        internal static readonly FieldInfo Founded = AccessTools.Field(Ct("SettlementRecord"), "Founded");
        internal static readonly MethodInfo MapOwner = AccessTools.Method(Ct("ColonyFactions"), "ColonyOfMap",
            new[] { Ct("SettlementData"), typeof(Map) });
    }

    internal static int Colony(Faction faction)
    {
        if (faction?.def?.isPlayer != true || Registry.Rules.GetValue(null) is not { } rules) return 0;
        return Resolve(Registry.Sites.GetValue(rules) as IList, faction.loadID);
    }

    internal static int Resolve(IList sites, int faction)
    {
        if (sites == null || faction < 0) return 0;
        int result = 0;
        foreach (var site in sites)
        {
            if (site == null) return 0;
            if ((int)Registry.FactionId.GetValue(site) != faction) continue;
            if (result != 0 || Registry.Pending.GetValue(site) is true || Registry.Retired.GetValue(site) is true ||
                Registry.Founded.GetValue(site) is not true)
                return 0;
            result = (int)Registry.Id.GetValue(site);
            if (result <= 0) return 0;
        }
        return result;
    }

    internal static bool Allowed(bool active, int group, int faction, int member, int owner) =>
        active ? group > 0 && group == faction && group == member && group == owner
            : group == 0 && faction == 0 && member == 0 && owner == -1;

    internal static bool Authorized(int slot, Pawn pawn, out int colony)
    {
        colony = -1;
        if (!Host || Multiplayer.CurrentPlayer != slot || pawn?.Faction?.def?.isPlayer != true ||
            pawn.Dead || pawn.Destroyed || Registry.Data.GetValue(null) is not { } data ||
            Registry.Sites.GetValue(data) is not IList sites || Registry.Members.GetValue(data) is not IDictionary members)
            return false;
        var player = Multiplayer.Players.SingleOrDefault(p => p.Slot == slot);
        if (player == null || !player.Connected || player.IsSpectator || Multiplayer.ControlRefusal(slot, pawn) != "")
            return false;
        colony = player.Colony;
        return Allowed(sites.Count > 0, colony, Resolve(sites, pawn.Faction.loadID),
            members[slot] is int member ? member : 0, Multiplayer.ThingColony(pawn));
    }

    internal static bool MapAllowed(Map map, Faction faction, int colony)
    {
        if (map == null || map.Disposed || map.IsPocketMap || !Find.Maps.Contains(map) ||
            map.Parent?.Spawned != true || map.Parent.Map != map || faction?.def?.isPlayer != true ||
            Registry.Data.GetValue(null) is not { } data || Registry.Sites.GetValue(data) is not IList sites ||
            (sites.Count == 0 ? colony != 0 : colony <= 0 || Resolve(sites, faction.loadID) != colony))
            return false;
        int count = 0;
        foreach (var site in sites)
        {
            if ((int)Registry.MapId.GetValue(site) != map.uniqueID) continue;
            if (++count > 1 || Registry.Retired.GetValue(site) is true || Registry.Pending.GetValue(site) is true ||
                (int)Registry.Id.GetValue(site) != colony || (int)Registry.FactionId.GetValue(site) != faction.loadID)
                return false;
        }
        int owner = (int)Registry.MapOwner.Invoke(null, new object[] { data, map });
        return map.ParentFaction == faction ? owner == colony :
            count == 0 && owner == 0 && map.ParentFaction?.def?.isPlayer != true && !map.IsPlayerHome;
    }
}
