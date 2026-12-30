using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using Verse;

internal static class ArrivalChecks
{
    private static Map observedMap;
    private static bool playersComing;

    internal static void Run(Action<bool, string> check)
    {
        var clockType = AccessTools.TypeByName("ColonyTogether.MmoClock");
        var installed = AccessTools.DeclaredField(clockType, "installed");
        var clock = (MapComponent)RuntimeHelpers.GetUninitializedObject(
            AccessTools.TypeByName("ColonyTogether.MmoMapClock"));
        var frozen = AccessTools.DeclaredField(clock.GetType(), "Frozen");
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        map.components = new List<MapComponent> { clock };

        var incoming = AccessTools.DeclaredMethod(AccessTools.TypeByName("ColonyTogether.MmoMove"),
            "PlayersComing", new[] { typeof(Map) });
        var harmony = new Harmony("isolated.wtw.arrival");
        harmony.Patch(incoming, prefix: new HarmonyMethod(typeof(ArrivalChecks), nameof(PlayersComing)));
        object originalInstalled = installed.GetValue(null);
        try
        {
            var gate = typeof(Startup).Assembly.GetType("MPCompat_WalkTheWorld.ArrivalGate");
            check(gate != null, "travel has a loaded-map entry preflight");
            var blocked = AccessTools.DeclaredMethod(gate, "Blocked", new[] { typeof(Map) })
                .CreateDelegate<Func<Map, bool>>();
            check(!blocked(null), "no loaded destination to block");

            installed.SetValue(null, false);
            frozen.SetValue(clock, true);
            check(!blocked(map) && observedMap == null, "inactive CT map clocks do not block travel");

            installed.SetValue(null, true);
            frozen.SetValue(clock, false);
            check(!blocked(map) && observedMap == null, "running map avoids the incoming-travel query");

            frozen.SetValue(clock, true);
            check(blocked(map) && observedMap == map, "frozen map with no pending arrival blocks departure");

            playersComing = true;
            observedMap = null;
            check(!blocked(map) && observedMap == map, "CT permits entry when players are already coming");
        }
        finally
        {
            installed.SetValue(null, originalInstalled);
            harmony.Unpatch(incoming, HarmonyPatchType.Prefix, harmony.Id);
            observedMap = null;
            playersComing = false;
        }
    }

    private static bool PlayersComing(Map map, ref bool __result)
    {
        observedMap = map;
        __result = playersComing;
        return false;
    }
}
