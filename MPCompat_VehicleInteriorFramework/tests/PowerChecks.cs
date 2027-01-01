using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class PowerChecks
{
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static bool host;
    private static bool Host(ref bool __result) { __result = host; return false; }

    private static Building Device(CompPower comp, CompProperties_Power props)
    {
        Building thing = Empty<Building>();
        thing.def = Empty<ThingDef>();
        thing.def.comps = new() { props };
        props.compClass = comp.GetType();
        comp.parent = thing;
        comp.props = props;
        AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(thing, new List<ThingComp> { comp });
        AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(thing, (sbyte)-1);
        return thing;
    }

    // Runs last in the disposable startup process. Use CT's real pocket clock and VIF's real bus.
    internal static void Run(Harmony sandbox, Action<bool, string> check)
    {
        sandbox.Patch(AccessTools.PropertyGetter(typeof(Bridge), "Active"), prefix: new HarmonyMethod(typeof(PowerChecks), nameof(Host)));
        foreach (Type t in new[] { typeof(Bridge), Bridge.Ct("ColonyClocks") })
            sandbox.Patch(AccessTools.PropertyGetter(t, "Host"), prefix: new HarmonyMethod(typeof(PowerChecks), nameof(Host)));
        Current.Game = Empty<Game>();
        Current.Game.tickManager = Empty<TickManager>();
        Current.ProgramState = ProgramState.Playing;
        var global = AccessTools.Field(typeof(TickManager), "ticksGameInt");
        global.SetValue(Find.TickManager, 13023600);
        Map source = Empty<Map>();
        source.info = Empty<MapInfo>();
        Type clockType = Bridge.Ct("MapClock");
        var clock = (MapComponent)RuntimeHelpers.GetUninitializedObject(clockType);
        source.components = new() { clock };
        AccessTools.Field(clockType, "On").SetValue(clock, true);
        var ticks = AccessTools.Field(clockType, "Ticks");
        ticks.SetValue(clock, 13023600);
        var parent = Empty<PocketMapParent>();
        parent.sourceMap = source;
        Map cabin = Empty<Map>();
        cabin.info = Empty<MapInfo>();
        cabin.info.isPocketMap = true;
        cabin.info.parent = parent;
        cabin.listerThings = new ListerThings(default);
        cabin.powerNetManager = new PowerNetManager(cabin);
        Type type = Bridge.Vif("VehicleInteriorFramework.InteriorUtilities");
        object utilities = Activator.CreateInstance(type, cabin);
        var stamp = AccessTools.Field(type, "membersTick");
        stamp.SetValue(utilities, 14960953);
        var refresh = AccessTools.Method(type, "RefreshMembers");
        void Scan(bool force = false) => refresh.Invoke(utilities, new object[] { force });
        var lamp = new CompPowerTrader { powerOutputInt = -20 };
        var battery = new CompPowerBattery();
        AccessTools.Field(typeof(CompPowerBattery), "storedEnergy").SetValue(battery, 799f);
        Building light = Device(lamp, new CompProperties_Power());
        light.thingIDNumber = 100;
        cabin.listerThings.AllThings.Add(Device(battery, new CompProperties_Battery { storedEnergyMax = 800 }));
        cabin.listerThings.AllThings.Add(light);
        var bus = (PowerNet)AccessTools.Property(type, "Bus").GetValue(utilities);
        Scan();
        check(!bus.powerComps.Contains(lamp), "native interior power cache is untouched off host");
        host = true;
        Scan();
        check(bus.powerComps.Contains(lamp) && bus.batteryComps.Contains(battery), "lamp joins charged bus after a clock rollback");
        global.SetValue(Find.TickManager, 14960953);
        cabin.listerThings.AllThings.Remove(light);
        check(cabin.listerThings.AllThings.Single() != light, "lamp removed from map");
        Scan();
        check(bus.powerComps.Contains(lamp), "another colony cannot advance the interior power scan");
        ticks.SetValue(clock, 13023660);
        check((int)AccessTools.Method(Bridge.Ct("ColonyClocks"), "MapTick").Invoke(null, new object[] { cabin }) == 13023660,
            "interior power uses the source map clock");
        Scan();
        check(!bus.powerComps.Contains(lamp), "lamp removal discovered after 60 cabin ticks");
        cabin.listerThings.AllThings.Add(light);
        Scan(true);
        check(bus.powerComps.Count == 1 && (int)stamp.GetValue(utilities) == 13023660, "forced interior power refresh uses cabin time");
        // Stub a linked vehicle away from the colony grid. Exercise the actual VIF map tick,
        // including the native guard that rejects duplicate PowerNet ticks inside a cabin.
        cabin.components = new() { (MapComponent)utilities };
        cabin.gameConditionManager = new GameConditionManager((World)null);
        foreach (string property in new[] { "IsInterior", "Active" })
            sandbox.Patch(AccessTools.PropertyGetter(type, property), prefix: new HarmonyMethod(typeof(PowerChecks), nameof(Host)));
        sandbox.Patch(AccessTools.Method(typeof(PowerNet), nameof(PowerNet.PowerNetTick)),
            prefix: new HarmonyMethod(Bridge.Vif("VehicleInteriorFramework.InteriorPowerTick"), "Prefix"));
        global.SetValue(Find.TickManager, 13023800);
        bus.PowerNetTick();
        check(!lamp.PowerOn, "interior power cannot be applied twice through the manager");
        ((MapComponent)utilities).MapComponentTick();
        check(lamp.PowerOn && battery.StoredEnergy < 799f, "native power tick starts the lamp and drains the cabin battery");
        AccessTools.Field(typeof(CompPowerBattery), "storedEnergy").SetValue(battery, 0f);
        global.SetValue(Find.TickManager, 13023820);
        ((MapComponent)utilities).MapComponentTick();
        check(!lamp.PowerOn, "empty cabin battery shuts the lamp off");
        TransitChecks.Run(sandbox, source, cabin, check);
        ClockTransfer(clockType, cabin, check);
        new CabinAccess(cabin).MapComponentTick();
        var sample = new CabinConstruction();
        check(!sample.Stalled(1, 240, 1) && !sample.Stalled(1, 480, 2) && sample.Stalled(1, 720, 2) &&
            !sample.Stalled(1, 960, 2) && !sample.Stalled(2, 1200, 2) && !sample.Stalled(2, 240, 2),
            "a stalled frame logs once and resets on progress, a new job or a clock rollback");
    }

    private static void ClockTransfer(Type clockType, Map cabin, Action<bool, string> check)
    {
        AccessTools.Field(typeof(Game), "maps").SetValue(Current.Game, new List<Map> { cabin });
        var oldClock = RuntimeHelpers.GetUninitializedObject(clockType);
        var newClock = RuntimeHelpers.GetUninitializedObject(clockType);
        foreach (var clock in new[] { oldClock, newClock })
            foreach (var type in new[] { TickerType.Normal, TickerType.Rare, TickerType.Long })
                AccessTools.Field(clockType, type.ToString()).SetValue(clock, new TickList(type));
        TickList Normal(object clock) => (TickList)AccessTools.Field(clockType, "Normal").GetValue(clock);
        List<Thing> Pending(object clock) => (List<Thing>)AccessTools.Field(typeof(TickList),
            "thingsToRegister").GetValue(Normal(clock));
        var stale = new Thing { def = new ThingDef(), thingIDNumber = 900 };
        AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(stale, (sbyte)120);
        var lamp = new Thing { def = new ThingDef { tickerType = TickerType.Normal }, thingIDNumber = 901 };
        AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(lamp, (sbyte)0);
        cabin.listerThings.AllThings.Add(lamp);
        Normal(oldClock).RegisterThing(stale);
        Normal(oldClock).RegisterThing(lamp);
        Normal(newClock).RegisterThing(lamp);
        AccessTools.Method(typeof(OwnershipClock), "MoveTickRegistrations").Invoke(null, new[] { cabin, oldClock, newClock });
        check(Pending(oldClock).SequenceEqual(new[]{stale}) && Pending(newClock).Count(t => t == lamp) == 1,
            "a stale foreign map index cannot interrupt cabin clock transfer or duplicate a tick");
    }
}
