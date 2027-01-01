using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

internal static class OwnershipClock
{
    private static PropertyInfo ctHost;
    private static Func<Map, int> mapTick;
    private static MethodInfo clockOf;
    private static MethodInfo shiftThings;
    private static MethodInfo shiftRecords;
    private static MethodInfo repace;
    private static MethodInfo ready;
    private static MethodInfo tag;
    private static Type clockType;
    private static FieldInfo on;
    private static FieldInfo ticks;
    private static FieldInfo normal;
    private static FieldInfo rare;
    private static FieldInfo longTicks;
    private static FieldInfo clockMap;
    private static readonly Dictionary<Map, Map> PreviousSources = new();

    internal static void Install(Harmony harmony, Type vehicleComponent)
    {
        Type clocks = Bridge.Ct("ColonyClocks");
        clockType = Bridge.Ct("MapClock");
        ctHost = AccessTools.Property(clocks, "Host");
        mapTick = (AccessTools.Method(clocks, "MapTick", new[] { typeof(Map) })
            ?? throw new MissingMethodException(clocks.FullName, "MapTick")).CreateDelegate<Func<Map, int>>();
        clockOf = AccessTools.Method(clocks, "Of", new[] { typeof(Map) });
        shiftThings = AccessTools.Method(clocks, "ShiftThings", new[] { typeof(Map), typeof(int) });
        shiftRecords = AccessTools.Method(Bridge.Ct("ColonyClockMapRecords"), "Shift", new[] { typeof(Map), typeof(int) });
        repace = AccessTools.Method(clocks, "Repace");
        ready = AccessTools.Method(clocks, "MapReady", new[] { typeof(Map), clockType });
        tag = AccessTools.Method(clocks, "Tag", new[] { typeof(Thing), typeof(int) });
        on = AccessTools.Field(clockType, "On");
        ticks = AccessTools.Field(clockType, "Ticks");
        normal = AccessTools.Field(clockType, "Normal");
        rare = AccessTools.Field(clockType, "Rare");
        longTicks = AccessTools.Field(clockType, "Long");
        clockMap = AccessTools.Field(typeof(MapComponent), "map");
        if (new MemberInfo[] { ctHost, clockOf, shiftThings, shiftRecords, repace, ready, tag, on, ticks,
                normal, rare, longTicks, clockMap }.Any(member => member == null))
            throw new MissingMemberException("ColonyTogether clock bindings");

        Type utilities = Bridge.Vif("VehicleInteriorFramework.InteriorUtilities");
        var refresh = AccessTools.DeclaredMethod(utilities, "RefreshMembers", new[] { typeof(bool) });
        if (refresh == null || AccessTools.Field(utilities, "membersTick")?.FieldType != typeof(int))
            throw new MissingMemberException("VIF interior power refresh");
        harmony.Patch(refresh, new HarmonyMethod(typeof(OwnershipClock), nameof(BeforePowerScan)),
            new HarmonyMethod(typeof(OwnershipClock), nameof(AfterPowerScan)));

        foreach (string name in new[] { "UpdateWealthSourceMap", "PostDeSpawn" })
        {
            MethodInfo target = AccessTools.Method(vehicleComponent, name)
                ?? throw new MissingMethodException(vehicleComponent.FullName, name);
            harmony.Patch(target, new HarmonyMethod(typeof(OwnershipClock), nameof(BeforeSourceChange)),
                new HarmonyMethod(typeof(OwnershipClock), nameof(AfterSourceChange)));
        }

        harmony.Patch(AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate)),
            new HarmonyMethod(typeof(OwnershipClock), nameof(ApplyPending)) { priority = Priority.First + 1 });
    }

    private static bool IsClockHost() => Bridge.Active && Bridge.Host && ctHost?.GetValue(null) is true;

    // VIF scans every interior from other maps' power ticks as well as from its own.
    // Measure the native 60-tick cache on the cabin's clock, including after a source change.
    private static bool BeforePowerScan(MapComponent __instance, int ___membersTick, ref bool __0, out int? __state)
    {
        __state = null;
        if (Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive || !IsClockHost())
            return true;

        int now = mapTick(__instance.map);
        if (!__0 && ___membersTick != -999 && (long)now - ___membersTick is >= 0 and < 60)
            return false;

        // Keep VIF's first-scan mesh invalidation and all native connection logic.
        __state = now;
        __0 = true;
        return true;
    }

    private static void AfterPowerScan(int? __state, ref int ___membersTick)
    {
        if (__state.HasValue)
            ___membersTick = __state.Value;
    }

    private static void BeforeSourceChange(ThingComp __instance, out (Map Interior, Map Source) __state)
    {
        // CT rebuilds its tick queues during load. Only migrate between clocks in a running world.
        Map interior = Current.ProgramState == ProgramState.Playing && Scribe.mode == LoadSaveMode.Inactive &&
            IsClockHost() && __instance.parent is Pawn vehicle ? Bridge.Interior(vehicle) : null;
        __state = (interior, EffectiveSource(interior, interior?.PocketMapParent?.sourceMap));
    }

    private static void AfterSourceChange((Map Interior, Map Source) __state)
    {
        Map interior = __state.Interior;
        if (interior == null || EffectiveSource(interior, interior.PocketMapParent?.sourceMap) == __state.Source)
            return;

        lock (PreviousSources)
            PreviousSources.TryAdd(interior, __state.Source);
    }

    private static Map EffectiveSource(Map interior, Map source)
    {
        return source != null && source != interior && !source.IsPocketMap ? source : null;
    }

    private static void ApplyPending()
    {
        KeyValuePair<Map, Map>[] pending;
        lock (PreviousSources)
        {
            if (PreviousSources.Count == 0)
                return;
            pending = PreviousSources.ToArray();
            PreviousSources.Clear();
        }
        if (!IsClockHost())
            return;

        foreach ((Map interior, Map previous) in pending)
        {
            if (interior.Disposed || !Find.Maps.Contains(interior))
                continue;
            try
            {
                if (!Migrate(interior, previous))
                {
                    lock (PreviousSources)
                        PreviousSources[interior] = previous;
                }
            }
            catch (Exception error)
            {
                // Replaying a partially completed shift can apply the date delta twice.
                Log.ErrorOnce($"[MPCompat_VehicleInteriorFramework] Clock migration failed on map {interior.uniqueID}. Check before saving. {error}", interior.uniqueID ^ 8831452);
            }
        }
    }

    private static bool Migrate(Map interior, Map previous)
    {
        Map source = EffectiveSource(interior, interior.PocketMapParent?.sourceMap);
        if (source == previous)
            return true;
        MapComponent ownClock = interior.GetComponent(clockType);
        if (ownClock == null)
            return false;

        object oldClock = previous == null ? ownClock : clockOf.Invoke(null, new object[] { previous });
        object target = source == null ? ownClock : clockOf.Invoke(null, new object[] { source });
        if (target == null)
            return false;
        int previousTick = IsOn(oldClock) ? (int)ticks.GetValue(oldClock) : Find.TickManager.TicksGame;
        if (source == null)
        {
            ticks.SetValue(ownClock, previousTick);
            on.SetValue(ownClock, true);
        }
        int delta = (int)ticks.GetValue(target) - previousTick;
        if (delta != 0)
        {
            shiftThings.Invoke(null, new object[] { interior, delta });
            shiftRecords.Invoke(null, new object[] { interior, delta });
        }

        if (IsOn(oldClock))
            MoveTickRegistrations(interior, oldClock, target);
        else
            ready.Invoke(null, new object[] { interior, ownClock });

        if (tag != null && clockMap.GetValue(target) is Map clockOwner)
        {
            var things = new List<Thing>();
            ThingOwnerUtility.GetAllThingsRecursively(interior, ThingRequest.ForGroup(ThingRequestGroup.Everything),
                things, allowUnreal: true);
            foreach (Thing thing in things)
                tag.Invoke(null, new object[] { thing, clockOwner.uniqueID });
        }

        repace.Invoke(null, null);
        return true;
    }

    private static bool IsOn(object clock) => clock != null && on.GetValue(clock) is true;

    private static void MoveTickRegistrations(Map interior, object oldClock, object target)
    {
        if (ReferenceEquals(oldClock, target))
            return;

        // A removed map can leave a stale Thing.Map index in a shared queue.
        // Only move the objects we are about to register from this cabin.
        var members = new HashSet<Thing>(interior.listerThings.AllThings, ReferenceEqualityComparer.Instance);
        foreach (FieldInfo field in new[] { normal, rare, longTicks })
        {
            ((TickList)field.GetValue(oldClock)).RemoveWhere(members.Contains);
            ((TickList)field.GetValue(target)).RemoveWhere(members.Contains);
        }

        TickList normalTicks = (TickList)normal.GetValue(target);
        TickList rareTicks = (TickList)rare.GetValue(target);
        TickList longIntervalTicks = (TickList)longTicks.GetValue(target);
        foreach (Thing thing in interior.listerThings.AllThings)
        {
            TickList list = thing is IThingHolder ? normalTicks : thing.def.tickerType switch
            {
                TickerType.Normal => normalTicks,
                TickerType.Rare => rareTicks,
                TickerType.Long => longIntervalTicks,
                _ => null
            };
            list?.RegisterThing(thing);
        }
    }
}
