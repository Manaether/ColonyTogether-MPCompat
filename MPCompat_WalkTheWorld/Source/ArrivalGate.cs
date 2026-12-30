using System;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace MPCompat_WalkTheWorld;

internal static class ArrivalGate
{
    private static readonly Func<Map, bool> frozen = Bind("ColonyTogether.MmoClock", "Frozen");
    private static readonly Func<Map, bool> playersComing = Bind("ColonyTogether.MmoMove", "PlayersComing");

    // CT can decline entry in place, without sending the caravan to the destination.
    // Its incoming-travel query is only relevant for a frozen map.
    internal static bool Blocked(Map map) =>
        map != null && frozen?.Invoke(map) == true && playersComing?.Invoke(map) != true;

    // With non-immediate clocks CT substitutes a vanilla arrival action, which
    // cannot revalidate an alliance. Never queue that action on a visitor's behalf.
    internal static bool UnsafeDelay(bool paced, bool visiting, bool stopped) => paced && (visiting || stopped);

    internal static bool Delayed(Map map, WorldObject sender, bool visiting)
    {
        var time = AccessTools.TypeByName("ColonyTogether.ReinforcementTime");
        if (time == null || AccessTools.PropertyGetter(time, "Active")?.Invoke(null, null) is not true)
            return false;
        var clock = AccessTools.DeclaredMethod(time, "Destination", new[] { typeof(PlanetTile) })
            ?.Invoke(null, new object[] { map.Tile });
        if (clock == null) return false;
        var mode = AccessTools.DeclaredMethod(time, "Mode", new[] { typeof(WorldObject), clock.GetType() })
            ?.Invoke(null, new[] { sender, clock });
        bool stopped = AccessTools.Field(clock.GetType(), "Speed")?.GetValue(clock) is int speed && speed <= 0;
        return UnsafeDelay(mode?.ToString() != "Immediate", visiting, stopped);
    }

    private static Func<Map, bool> Bind(string typeName, string methodName)
    {
        var type = AccessTools.TypeByName(typeName);
        if (type == null) return null;
        var method = AccessTools.DeclaredMethod(type, methodName, new[] { typeof(Map) });
        return method is { IsStatic: true } && method.ReturnType == typeof(bool)
            ? method.CreateDelegate<Func<Map, bool>>()
            : null;
    }
}
