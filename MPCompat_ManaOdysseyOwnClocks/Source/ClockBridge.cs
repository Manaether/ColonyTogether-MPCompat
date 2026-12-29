using System;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks
{
    internal static class ClockBridge
    {
        private static bool initialized;
        private static bool hasClocksApi;

        private static Func<bool> getHost;
        private static Func<int> getWorldNow;
        private static MethodInfo clockOfMap;
        private static FieldInfo mapClockOn;
        private static FieldInfo mapClockTicks;
        private static Func<bool> getHasClocks;
        private static Func<int, int?> appliedTick;
        private static Func<int, int?> tickOfMap;

        internal static bool HasClocksBridge => hasClocksApi;

        internal static bool IsClient => Multiplayer.InSession && !Multiplayer.IsHost;

        internal static void Init()
        {
            if (initialized) return;
            initialized = true;

            try
            {
                Type clocksType = AccessTools.TypeByName("ColonyTogether.ColonyClocks");
                Type mapClockType = AccessTools.TypeByName("ColonyTogether.MapClock");
                if (clocksType != null && mapClockType != null)
                {
                    MethodInfo hostGetter = AccessTools.PropertyGetter(clocksType, "Host");
                    if (hostGetter != null)
                        getHost = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), hostGetter);

                    MethodInfo worldNowGetter = AccessTools.PropertyGetter(clocksType, "WorldNow");
                    if (worldNowGetter != null)
                        getWorldNow = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), worldNowGetter);

                    clockOfMap = AccessTools.Method(clocksType, "Of", new[] { typeof(Map) });
                    mapClockOn = AccessTools.Field(mapClockType, "On");
                    mapClockTicks = AccessTools.Field(mapClockType, "Ticks");
                }

                Type viewType = AccessTools.TypeByName("ColonyTogether.ColonyClockView");
                if (viewType != null)
                {
                    MethodInfo hasClocksGetter = AccessTools.PropertyGetter(viewType, "HasClocks");
                    if (hasClocksGetter != null)
                        getHasClocks = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), hasClocksGetter);

                    MethodInfo appliedMethod = AccessTools.Method(viewType, "AppliedTick", new[] { typeof(int) });
                    if (appliedMethod != null)
                        appliedTick = (Func<int, int?>)Delegate.CreateDelegate(typeof(Func<int, int?>), appliedMethod);

                    MethodInfo tickOfMapMethod = AccessTools.Method(viewType, "TickOfMap", new[] { typeof(int) });
                    if (tickOfMapMethod != null)
                        tickOfMap = (Func<int, int?>)Delegate.CreateDelegate(typeof(Func<int, int?>), tickOfMapMethod);
                }

                hasClocksApi = getHost != null && getWorldNow != null
                    && clockOfMap?.IsStatic == true && clockOfMap.ReturnType == mapClockType
                    && mapClockOn?.FieldType == typeof(bool) && !mapClockOn.IsStatic
                    && mapClockTicks?.FieldType == typeof(int) && !mapClockTicks.IsStatic
                    && getHasClocks != null && appliedTick != null && tickOfMap != null;
                if (!hasClocksApi && (clocksType != null || viewType != null))
                    Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Incomplete clock API. Falling back to game ticks.");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_ManaOdysseyOwnClocks] Optional OwnClocks bridge unavailable; falling back to Find.TickManager.TicksGame with clamping: {ex}", 0x4D4F4301);
                hasClocksApi = false;
                getHost = null;
                getWorldNow = null;
                clockOfMap = null;
                mapClockOn = null;
                mapClockTicks = null;
                getHasClocks = null;
                appliedTick = null;
                tickOfMap = null;
            }
        }

        internal static bool HostClocks => hasClocksApi && Multiplayer.InSession && Multiplayer.IsHost && getHost();

        // Never retire a global timer while any map could still be using it.
        internal static int EarliestTick(int now)
        {
            foreach (Map map in Find.Maps)
            {
                object clock = clockOfMap.Invoke(null, new object[] { map });
                if (clock != null && (bool)mapClockOn.GetValue(clock))
                    now = Math.Min(now, (int)mapClockTicks.GetValue(clock));
            }
            return now;
        }

        internal static int NowFor(ThingComp comp) => NowForThing(comp?.parent);

        internal static int NowForThing(Thing thing)
        {
            if (hasClocksApi && Multiplayer.InSession)
            {
                try
                {
                    Map map = thing?.MapHeld;
                    if (map != null && map.IsPocketMap)
                    {
                        Map src = map.PocketMapParent?.sourceMap;
                        if (src != null && !src.IsPocketMap) map = src;
                    }

                    if (getHost != null && getHost())
                    {
                        if (map != null && clockOfMap != null && mapClockOn != null && mapClockTicks != null)
                        {
                            object mc = clockOfMap.Invoke(null, new object[] { map });
                            if (mc != null && (bool)mapClockOn.GetValue(mc))
                                return (int)mapClockTicks.GetValue(mc);
                        }
                        if (getWorldNow != null)
                            return getWorldNow();
                    }
                    else if (getHasClocks != null && getHasClocks())
                    {
                        if (map != null)
                        {
                            int? t = appliedTick?.Invoke(map.uniqueID) ?? tickOfMap?.Invoke(map.uniqueID);
                            if (t.HasValue) return t.Value;
                        }
                        else
                        {
                            int? t = tickOfMap?.Invoke(-1);
                            if (t.HasValue) return t.Value;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.ErrorOnce($"[MPCompat_ManaOdysseyOwnClocks] Error resolving OwnClocks tick: {ex}", 0x4D4F4302);
                }
            }

            return Find.TickManager?.TicksGame ?? 0;
        }
    }
}
