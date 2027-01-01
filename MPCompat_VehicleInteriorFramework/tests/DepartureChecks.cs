using System.Collections;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

internal static class DepartureChecks
{
    private sealed class Stack : Thing
    {
        public override bool CanStackWith(Thing other) => def == other.def;
    }

    private static Map cabin;
    private static Map origin;
    private static bool OnMap(ref Map __result) { __result = origin; return false; }
    internal static bool Host(ref bool __result)
    {
        if (cabin == null) return true;
        __result = true;
        return false;
    }
    private static bool Active(ref bool __result) { __result = true; return false; }
    private static bool NoWorld(ref int __result) { __result = 1; return false; }
    private static bool Open(ref Map __1, ref bool __result) { __1 = cabin; __result = true; return false; }
    private static bool Spawned(Thing __instance, ref bool __result)
    {
        __result = cabin.listerThings.AllThings.Contains(__instance);
        return false;
    }

    // Exercise the installed VIF LoadedItems, Row and CargoReady against the
    // six selected rows, a simulated cabin and one rider. No game is running.
    internal static void Run(Harmony sandbox, Action<bool, string> check)
    {
        var api = new CaravanBridge.Bindings();
        var type = api.Start.DeclaringType;
        var warning = AccessTools.DeclaredMethod(typeof(CaravanFormingUtility),
            nameof(CaravanFormingUtility.GetForceDepartWarningMessage));
        check(PatchProcessor.GetCurrentInstructions(warning).Count(i =>
            i.Calls(AccessTools.DeclaredMethod(typeof(CaravanDeparture), "SkipVanillaCargoList"))) == 1 &&
            Harmony.GetPatchInfo(warning).Postfixes.Any(p => p.owner == Startup.Id),
            "only Force departure's item list is redirected to VIF cargo counts");
        check(Harmony.GetPatchInfo(api.Start).Postfixes.Any(p => p.owner == Startup.Id) &&
            Harmony.GetPatchInfo(AccessTools.DeclaredMethod(type, "ExposeData")).Postfixes.Any(p => p.owner == Startup.Id),
            "crew inventory capture and recovery hooks are installed");
        var ready = AccessTools.DeclaredMethod(type, "CargoReady");
        var plan = (LordJob_FormAndSendCaravan)RuntimeHelpers.GetUninitializedObject(type);
        var lord = (Lord)RuntimeHelpers.GetUninitializedObject(typeof(Lord));
        lord.ownedPawns = new();
        AccessTools.Field(typeof(Lord), "curJob").SetValue(lord, plan);
        plan.lord = lord;
        var seats = AccessTools.Field(type, "seats");
        seats.SetValue(plan, Activator.CreateInstance(seats.FieldType));
        var mule = (Pawn)RuntimeHelpers.GetUninitializedObject(api.Vehicle);
        mule.thingIDNumber = 100;
        mule.def = new ThingDef { defName = "VVE_Mule", category = ThingCategory.Pawn };
        mule.inventory = new Pawn_InventoryTracker(mule);
        api.Handlers.SetValue(mule, Activator.CreateInstance(api.Handlers.FieldType));
        var aboard = new List<Pawn>();
        api.Aboard.SetValue(mule, aboard);
        var vehicles = (IList)Activator.CreateInstance(api.JobVehicles.FieldType);
        vehicles.Add(mule);
        api.JobVehicles.SetValue(plan, vehicles);
        mule.lord = lord;
        var driver = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        driver.thingIDNumber = 101;
        driver.def = new ThingDef { defName = "Human", category = ThingCategory.Pawn };
        driver.inventory = new Pawn_InventoryTracker(driver);
        AccessTools.Field(type, "passengers").SetValue(plan, new List<Pawn> { driver });
        cabin = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        origin = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        cabin.listerThings = new ListerThings(default);
        cabin.mapPawns = new MapPawns(cabin);
        plan.transferables = new();
        foreach (var (name, count) in new[] { ("MealLavish_Veg", 8), ("MedicineHerbal", 4), ("Bedroll", 1),
                     ("Leather_Bird", 17), ("Leather_Plain", 70), ("Steel", 10) })
        {
            var def = new ThingDef { defName = name, category = ThingCategory.Item, stackLimit = 75 };
            var stack = new Stack { def = def, thingIDNumber = 200 + plan.transferables.Count, stackCount = count };
            var row = new TransferableOneWay();
            row.things.Add(stack);
            row.AdjustTo(count);
            plan.transferables.Add(row);
            if (name == "Bedroll") mule.inventory.innerContainer.InnerListForReading.Add(stack);
            else cabin.listerThings.AllThings.Add(stack);
        }
        var ration = new Stack { def = new ThingDef { defName = "MealSurvivalPack", category = ThingCategory.Item },
            thingIDNumber = 300, stackCount = 1 };
        var sword = new Stack { def = new ThingDef { defName = "MeleeWeapon_MonoSword", category = ThingCategory.Item },
            thingIDNumber = 301, stackCount = 1 };
        var pockets = driver.inventory.innerContainer.InnerListForReading;
        pockets.Add(ration);
        pockets.Add(sword);
        ration.holdingOwner = sword.holdingOwner = driver.inventory.innerContainer;
        var spawned = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned));
        var active = AccessTools.PropertyGetter(typeof(Bridge), "Active");
        // This inventory-only fixture has no map owners. ForceCommandChecks
        // exercises this boundary with real CT settlement records.
        var live = AccessTools.Method(typeof(CaravanBridge),"Recheck");
        sandbox.Patch(live,prefix:new HarmonyMethod(typeof(DepartureChecks),nameof(NoWorld)));
        sandbox.Patch(active, prefix: new HarmonyMethod(typeof(DepartureChecks), nameof(Active)));
        sandbox.Patch(spawned, prefix: new HarmonyMethod(typeof(DepartureChecks), nameof(Spawned)));
        sandbox.Patch(api.OpenInterior, prefix: new HarmonyMethod(typeof(DepartureChecks), nameof(Open)));
        bool Ready() => ready.Invoke(plan, null) is true;
        try
        {
            check(Ready(), "six complete cargo rows are ready while the driver is outside");
            var startRows = plan.transferables.ToList();
            foreach (var member in new[] { mule, driver })
            {
                var row = new TransferableOneWay();
                member.stackCount = 1;
                row.things.Add(member);
                row.AdjustTo(1);
                startRows.Add(row);
            }
            var mapGetter = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Map));
            sandbox.Patch(mapGetter, prefix: new HarmonyMethod(typeof(DepartureChecks), nameof(OnMap)));
            CaravanDeparture.Belongings snapshot;
            try
            {
                CaravanDeparture.BeforeStart(startRows, (IEnumerable<Pawn>)vehicles, false, out snapshot);
                CaravanDeparture.BeforeStart(startRows, (IEnumerable<Pawn>)vehicles, true, out var reform);
                check(snapshot?.entries.Count == 6 && reform == null, "normal formation captures only the outside driver's two stacks");
            }
            finally { sandbox.Unpatch(mapGetter, HarmonyPatchType.Prefix, sandbox.Id); }
            aboard.Add(driver);
            check(!Ready(), "unpatched VIF cargo accounting rejects a seated driver with unlisted belongings");
            CaravanDeparture.AfterStart((IEnumerable<Pawn>)vehicles, snapshot, true);
            check(Ready(), "boarding with a personal survival meal and monosword keeps the six cargo rows ready");
            check(!CaravanDeparture.Differences(plan).Any() && pockets.SequenceEqual(new[] { ration, sword }),
                "full loads show no outstanding cargo and personal gear stays with the driver");
            var weighed = (IEnumerable<Thing>)AccessTools.DeclaredMethod(typeof(Payload), "Contents")
                .Invoke(null, new object[] { mule });
            check(weighed.Contains(sword) && weighed.Contains(ration), "payload still weighs both personal items");
            mule.inventory.innerContainer.InnerListForReading.Add(sword);
            check(weighed.Count(t => ReferenceEquals(t, sword)) == 1, "overlapping cabin and seated inventories report a physical stack only once");
            mule.inventory.innerContainer.InnerListForReading.Remove(sword);
            var meals = plan.transferables[0];
            meals.AnyThing.stackCount = 5;
            check(!Ready() && CaravanDeparture.Differences(plan).Single() == (meals.AnyThing, 3L) && meals.CountToTransfer == 8,
                "three missing meals still block readiness and the warning lists only those three");
            meals.AnyThing.stackCount = 8;
            ration.def = meals.ThingDef;
            meals.things.Add(ration);
            check(Ready(), "late VIF source refresh cannot turn an identical pocket meal into a ninth cargo meal");
            check(CaravanDeparture.Personal(plan, aboard, ration) && !CaravanDeparture.Personal(plan, aboard, meals.AnyThing) &&
                PatchProcessor.GetOriginalInstructions(AccessTools.DeclaredMethod(typeof(CaravanBridge), "GuardPackingHaul"))
                    .Any(i => i.Calls(AccessTools.DeclaredMethod(typeof(CaravanDeparture), "Personal"))),
                "the packing haul guard protects personal meals from substitute loading");
            meals.AnyThing.stackCount = 7;
            check(!Ready() && CaravanDeparture.Differences(plan).Single() == (meals.AnyThing, 1L),
                "a personal meal cannot fill a real shortage");
            meals.AnyThing.stackCount = 8;
            ration.stackCount = 2;
            check(!Ready() && CaravanDeparture.Differences(plan).Single() == (meals.AnyThing, -2L),
                "enlarging a pocket stack re-enables normal checks and flags the excess");
            ration.stackCount = 1;
            pockets.Remove(sword);
            sword.holdingOwner = null;
            cabin.listerThings.AllThings.Add(sword);
            check(!Ready() && CaravanDeparture.Differences(plan).Single() == (sword, -1L),
                "a sword dropped onto the cabin floor is unlisted cargo again");
            cabin.listerThings.AllThings.Remove(sword);
            pockets.Add(sword);
            sword.holdingOwner = driver.inventory.innerContainer;
            var offered = CaravanDeparture.Capture(new[] { driver }, plan.transferables);
            CaravanDeparture.Attach(plan, offered);
            check(!Ready(), "a pocket item explicitly present in the starting manifest is counted");
            CaravanDeparture.Attach(plan, snapshot);
            var file = Path.Combine(Directory.CreateTempSubdirectory("vif-crew-").FullName, "crew-inventory.xml");
            Scribe.saver.InitSaving(file, "plan");
            CaravanDeparture.Expose(plan);
            Scribe.saver.FinalizeSaving();
            CaravanDeparture.Attach(plan, null);
            Scribe.loader.InitLoading(file);
            CaravanDeparture.Expose(plan);
            Scribe.loader.FinalizeLoading();
            check(Ready(), "Scribe restores the personal inventory record from isolated XML");
            File.WriteAllText(file, "<plan/>");
            Scribe.loader.InitLoading(file);
            CaravanDeparture.Expose(plan);
            Scribe.loader.FinalizeLoading();
            check(!Ready(), "older plans without inventory records retain strict VIF behavior");
            CaravanDeparture.Attach(plan, new CaravanDeparture.Belongings { entries = new() { 1, 2 } });
            check(!Ready(), "incomplete records do not relax cargo validation");
            meals.AnyThing.stackCount = 5;
            var projected = AccessTools.DeclaredMethod(type, "ProjectedCount");
            var canLeave = AccessTools.DeclaredMethod(type, "ReadyToLeave");
            check(!CaravanBridge.ForceApproved(plan) && !Ready(), "normal packing still waits for missing supplies");
            check(CaravanStatus.Describe(plan).Contains("Missing") && CaravanStatus.Describe(plan).Contains("MealLavish"),
                "normal packing displays a shortage before unlisted extra items");
            File.WriteAllText(file,"<plan><aeVifStopItemLoading>true</aeVifStopItemLoading></plan>");
            Scribe.loader.InitLoading(file);
            CaravanDeparture.Expose(plan);
            Scribe.loader.FinalizeLoading();
            check(CaravanBridge.ForceApproved(plan), "legacy forced jobs load without a saved colony field");
            check(Ready() && meals.CountToTransfer == 8 && meals.AnyThing.stackCount == 5,
                "confirmed force skips unmet quantities without modifying the order or any physical cargo");
            int Project(TransferableOneWay row) => (int)projected.Invoke(plan, new object[] { row, null, null, null });
            check(Project(meals) == 8 && Project(null) == 0,
                "forced packing requests neither loading missing goods nor unloading extra goods");
            aboard.Clear();
            check(canLeave.Invoke(plan, null) is false, "Force still waits for the selected driver to board");
            aboard.Add(driver);
            check(canLeave.Invoke(plan, null) is true, "the native VIF departure gate passes after boarding with short cargo");
            check(CaravanStatus.Describe(plan).Contains("Force") && !CaravanStatus.Describe(plan).Contains("MealLavish"),
                "forced status does not show cargo discrepancies as blocking");
            var steel = plan.transferables.Last();
            steel.AnyThing.stackCount += 4;
            check(canLeave.Invoke(plan,null) is true && Project(steel)==10 && steel.AnyThing.stackCount==14 &&
                meals.AnyThing.stackCount==5 && pockets.Contains(sword),
                "shortage, surplus and unlisted inventory coexist without changing actual stock");
            ForceHaulChecks.Run(plan, mule, driver, origin, meals.AnyThing, check);
            var other = (LordJob_FormAndSendCaravan)RuntimeHelpers.GetUninitializedObject(type);
            check(!CaravanBridge.ForceApproved(other), "forcing a plan cannot change another caravan");
            Scribe.saver.InitSaving(file, "plan");
            CaravanDeparture.Expose(plan);
            Scribe.saver.FinalizeSaving();
            Scribe.loader.InitLoading(file);
            CaravanDeparture.Expose(other);
            Scribe.loader.FinalizeLoading();
            check(CaravanBridge.ForceApproved(other), "forced departure persists through a Scribe round trip");
            check(CaravanBridge.ForceOnHost(-1, -1, -1) < 0, "offline or stale force command is rejected");
            var failure = AccessTools.DeclaredMethod(typeof(CaravanBridge), "ForceFailure");
            check(failure != null && new[] {-1,-2,-3,-4,-5,-6,-7,-8,-9,-10}.Select(n =>
                (string)failure.Invoke(null,new object[]{n})).Distinct().Count()==10,
                "guest can distinguish busy, authority, plan, vehicle, crew, mass, map, cabin, cargo and completed blockers");
        }
        finally
        {
            sandbox.Unpatch(api.OpenInterior, HarmonyPatchType.Prefix, sandbox.Id);
            sandbox.Unpatch(active, HarmonyPatchType.Prefix, sandbox.Id);
            sandbox.Unpatch(live, HarmonyPatchType.Prefix, sandbox.Id);
            sandbox.Unpatch(spawned, HarmonyPatchType.Prefix, sandbox.Id);
            cabin = null;
            origin = null;
        }
    }
}
