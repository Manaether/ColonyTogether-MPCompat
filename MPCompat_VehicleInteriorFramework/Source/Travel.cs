using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

internal static class Travel
{
    private sealed record Link(Pawn Vehicle, Map Pocket);
    private static readonly ConditionalWeakTable<object, Link> links = new();
    private static Type interiorComponent;
    private static PropertyInfo closing;

    internal static MethodInfo[] WalkMethods(Type travel)
    {
        if (travel == null) return null;
        var methods = new[]
        {
            AccessTools.DeclaredMethod(travel, "Capture", new[] { typeof(Pawn) }),
            AccessTools.DeclaredMethod(travel, "StillTogether", Type.EmptyTypes),
            AccessTools.DeclaredMethod(travel, "InCaravan", new[] { typeof(Caravan) }),
            AccessTools.DeclaredMethod(travel, "Transfer", new[] { typeof(Map), typeof(Map), typeof(Faction) }),
            AccessTools.DeclaredMethod(travel, "ArrivedAtSite", new[] { typeof(Map), typeof(Faction) })
        };
        return methods.Any(m => m == null) || !methods[0].IsStatic || methods[0].ReturnType != travel ||
            methods.Skip(1).Any(m => m.IsStatic) || methods[1].ReturnType != typeof(bool) ||
            methods[2].ReturnType != typeof(bool) || methods[3].ReturnType != typeof(int) ||
            methods[4].ReturnType != typeof(bool) ? null : methods;
    }

    internal static MethodInfo[] TileMethods(Assembly walk)
    {
        Type WalkType(string name) => walk.GetType("MPCompat_WalkTheWorld." + name);
        MethodInfo Named(string type, string name)
        {
            var owner = WalkType(type);
            return owner == null ? null : AccessTools.DeclaredMethod(owner, name);
        }
        MethodInfo Local(string type, string name) =>
            WalkType(type)?.GetNestedTypes(AccessTools.all)
                .SelectMany(t => t.GetMethods(AccessTools.all))
                .SingleOrDefault(m => m.Name.StartsWith(name, StringComparison.Ordinal));

        var methods = new[]
        {
            Named("HostTravel", "Destination"),
            Named("PlayerVisits", "Destination"),
            Named("SettlementTravel", "Resolve"),
            Local("SiteTravel", "<Visit>g__Validate|"),
            Local("WorldCommands", "<WalkTile>g__Allowed|")
        };
        return methods.Any(m => m == null) ? null : methods;
    }

    internal static IEnumerable<CodeInstruction> FilterTileLookups(IEnumerable<CodeInstruction> instructions)
    {
        var getter = AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps));
        var lookup = AccessTools.DeclaredMethod(typeof(Travel), nameof(ExteriorMaps));
        var code = instructions.ToList();
        var reads = code.Where(i => i.Calls(getter)).ToArray();
        if (reads.Length == 0) throw new InvalidOperationException("Missing Walk the World tile lookup.");
        foreach (var instruction in reads)
        {
            instruction.opcode = OpCodes.Call;
            instruction.operand = lookup;
        }
        return code;
    }

    private static List<Map> ExteriorMaps()
    {
        var maps = Find.Maps;
        return Bridge.Active ? WithoutInteriors(maps, interiorComponent) : maps;
    }

    internal static List<Map> WithoutInteriors(List<Map> maps, Type component)
    {
        bool Cabin(Map map) => map.IsPocketMap && map.components.Any(component.IsInstanceOfType);
        return maps.Any(Cabin) ? maps.Where(map => !Cabin(map)).ToList() : maps;
    }

    internal static void Install(Harmony h)
    {
        var travel = AccessTools.TypeByName("MPCompat_WalkTheWorld.VehicleTravel");
        if (travel == null) return;
        var methods = WalkMethods(travel);
        var tileMethods = TileMethods(travel.Assembly);
        interiorComponent = Bridge.Vif("RVwithPD.InteriorSpaceMapComponent");
        closing = interiorComponent == null ? null : AccessTools.DeclaredProperty(interiorComponent, "Closing");
        if (methods == null || tileMethods == null || closing?.PropertyType != typeof(bool))
            throw new InvalidOperationException("Unsupported Walk the World or vehicle interior travel hooks.");
        HarmonyMethod Hook(string name) => new(typeof(Travel), name);
        h.Patch(methods[0], prefix: Hook(nameof(BeforeCapture)), postfix: Hook(nameof(Captured)));
        var hooks = new[] { nameof(Recheck), nameof(Parked), nameof(Arrived), nameof(ArrivedAtSite) };
        for (int i = 0; i < hooks.Length; i++)
            h.Patch(methods[i + 1], postfix: Hook(hooks[i]));
        foreach (var method in tileMethods)
            h.Patch(method, transpiler: Hook(nameof(FilterTileLookups)));
    }

    internal static bool ValidLink(Pawn vehicle, Map expected, Map actual, Pawn owner, bool isClosing) =>
        expected != null && ReferenceEquals(expected, actual) && ReferenceEquals(vehicle, owner) && !isClosing;

    private static bool Intact(Link link)
    {
        var pocket = link.Pocket;
        if (link.Vehicle.Destroyed || pocket.Disposed || pocket.PocketMapParent == null) return false;
        var component = pocket.components.FirstOrDefault(c => interiorComponent.IsInstanceOfType(c));
        return ValidLink(link.Vehicle, pocket, Bridge.Interior(link.Vehicle), Bridge.Vehicle(pocket),
            component == null || closing.GetValue(component) is not false);
    }

    private static bool MayCarry(Link link) =>
        Intact(link) && link.Vehicle.Faction != null && link.Vehicle.Faction == Faction.OfPlayer && Payload.CanDepart(link.Vehicle) &&
        !link.Pocket.mapPawns.AllPawns.Any(p => !p.Dead && p.Faction != link.Vehicle.Faction &&
            p.Faction?.def?.isPlayer == true);

    private static bool BeforeCapture(Pawn __0, out Link __state)
    {
        __state = null;
        if (!Bridge.Active || __0 == null) return true;
        var pocket = Bridge.Interior(__0);
        if (pocket == null) return true;
        var link = new Link(__0, pocket);
        if (!Bridge.Host || !MayCarry(link)) return false;
        __state = link;
        return true;
    }

    private static void Captured(object __result, Link __state)
    {
        if (__result != null && __state != null)
            links.Add(__result, __state);
    }

    private static void Recheck(object __instance, ref bool __result)
    {
        if (__result && links.TryGetValue(__instance, out var link))
            __result = MayCarry(link);
    }

    private static void Parked(object __instance, Caravan __0, ref bool __result)
    {
        if (!__result || !links.TryGetValue(__instance, out var link)) return;
        if (!Intact(link))
        {
            __result = false;
            return;
        }
        RefreshLocation(link, __0.Tile, null);
    }

    private static void Arrived(object __instance, Map __1, ref int __result)
    {
        if (!links.TryGetValue(__instance, out var link)) return;
        if (!Intact(link))
        {
            if (__result >= 0) __result = -7;
            return;
        }
        if (link.Vehicle.Spawned && link.Vehicle.Map == __1)
            RefreshLocation(link, __1.Tile, __1);
    }

    private static void ArrivedAtSite(object __instance, Map __0, ref bool __result)
    {
        if (!__result || !links.TryGetValue(__instance, out var link)) return;
        __result = Intact(link);
        if (__result) RefreshLocation(link, __0.Tile, __0);
    }

    // VIF owns the map, cargo and occupants through travel. Update the existing pocket
    // parent's location before callers refresh the world list or inspect a quest arrival.
    private static void RefreshLocation(Link link, PlanetTile tile, Map exterior)
    {
        if (!tile.Valid) return;
        var parent = link.Pocket.PocketMapParent;
        parent.Tile = tile;
        parent.sourceMap = exterior;
    }
}
