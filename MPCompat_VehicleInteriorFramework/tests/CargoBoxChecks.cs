using System.Runtime.CompilerServices;
using System.Reflection;
using System.Xml.Linq;
using MPCompat_VehicleInteriorFramework;
using Verse;
using RimWorld;
using HarmonyLib;

internal static class CargoBoxChecks
{
    private static XElement Definition() =>
        XDocument.Load(Path.GetFullPath("../../../../Defs/CargoBox.xml", AppContext.BaseDirectory))
            .Root.Element("ThingDef");

    internal static void Setup()
    {
        var source = Definition();
        var fixture = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        fixture.defName = source.Element("defName").Value;
        fixture.thingClass = typeof(CargoBox).Assembly.GetType(source.Element("thingClass").Value, throwOnError: true);
        DefDatabase<ThingDef>.Add(fixture);
    }

    private sealed class FloorStack : Thing
    {
        internal int Removed, Restored;
        internal bool Fail;
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish) => Removed++;
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            if (Fail) { Fail = false; throw new InvalidOperationException("test registration failure"); }
            Restored++;
        }
    }

    private static bool linked;
    private static bool BoxState(ref bool __result) { __result = linked; return false; }
    private static Map cabin;
    private static bool OpenInterior(ref Map __1, ref bool __result) { __1 = cabin; __result = true; return false; }
    private static bool OnFloor(Thing __instance, ref bool __result)
    {
        __result = cabin.listerThings.AllThings.Contains(__instance);
        return false;
    }

    // Exercise VIF's real turret supply query before and after the shelf
    // receives a stack. Only the map link and spawned state are simulated.
    private static void TurretSupply(Pawn vehicle, Harmony sandbox, Action<bool, string> check)
    {
        cabin = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        cabin.listerThings = new ListerThings(default);
        cabin.mapPawns = new MapPawns(cabin);
        vehicle.inventory = new Pawn_InventoryTracker(vehicle);
        var ammo = (FloorStack)RuntimeHelpers.GetUninitializedObject(typeof(FloorStack));
        ammo.def = new ThingDef { category = ThingCategory.Item };
        ammo.stackCount = 12;
        var spawned = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned));
        var native = Bridge.Vif("VehicleInteriorFramework.InteriorTurretAmmo");
        var count = AccessTools.Method(native, "Count");
        int Count() => (int)count.Invoke(null, new object[] { vehicle.inventory, ammo.def });
        sandbox.Patch(spawned, prefix: new HarmonyMethod(typeof(CargoBoxChecks), nameof(OnFloor)));
        try
        {
            vehicle.inventory.innerContainer.InnerListForReading.Add(ammo);
            check(Count() == 12, "native turret supply counts vehicle inventory");
            vehicle.inventory.innerContainer.InnerListForReading.Remove(ammo);
            cabin.listerThings.AllThings.Add(ammo);
            check(Count() == 12, "native turret supply also counts the same stack on the interior floor");
            var items = AccessTools.Method(Bridge.Vif("VehicleInteriorFramework.InteriorCargo"), "Items");
            check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(native, "Reload")).Any(i => i.Calls(items)),
                "VIF reload uses the combined interior and inventory item list");
        }
        finally
        {
            sandbox.Unpatch(spawned, HarmonyPatchType.Prefix, sandbox.Id);
            cabin = null;
        }
    }

    private static int printed, drawn, initialized;
    private static bool BasePrint() { printed++; return false; }
    private static bool BaseDrawAt() { drawn++; return false; }
    private static bool BaseDynamicDrawPhaseAt() { initialized++; return false; }
    private static bool SkipUnityGraphics() => false;

    private static void Rendering(Harmony sandbox, Action<bool, string> check)
    {
        var box = (CargoBox)RuntimeHelpers.GetUninitializedObject(typeof(CargoBox));
        box.def = DefDatabase<ThingDef>.GetNamed("AE_VIF_CargoBox");
        var renderer = (AdaptiveStorage.StorageRenderer)RuntimeHelpers.GetUninitializedObject(typeof(AdaptiveStorage.StorageRenderer));
        AccessTools.Field(typeof(AdaptiveStorage.StorageRenderer), "<Parent>k__BackingField").SetValue(renderer, box);
        AccessTools.Field(typeof(AdaptiveStorage.ThingClass), "<Renderer>k__BackingField").SetValue(box, renderer);
        var layer = (SectionLayer)RuntimeHelpers.GetUninitializedObject(typeof(SectionLayer_ThingsGeneral));
        var methods = new[] {
            AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Graphic)),
            AccessTools.Method(typeof(AdaptiveStorage.StorageRenderer), "EnsureDataAtIndexMatches"),
            AccessTools.Method(typeof(AdaptiveStorage.ThingClass), "BasePrint"),
            AccessTools.Method(typeof(AdaptiveStorage.ThingClass), "BaseDrawAt"),
            AccessTools.Method(typeof(AdaptiveStorage.ThingClass), "BaseDynamicDrawPhaseAt")
        };
        var prefixes = new[] { nameof(SkipUnityGraphics), nameof(SkipUnityGraphics), nameof(BasePrint), nameof(BaseDrawAt), nameof(BaseDynamicDrawPhaseAt) };
        for (int i = 0; i < methods.Length; i++)
            sandbox.Patch(methods[i], prefix: new HarmonyMethod(typeof(CargoBoxChecks), prefixes[i]));

        try
        {
            renderer.BuildingGraphicsDirty = true;
            renderer.PrintAt(layer, default(ITransformable.TransformData));
            check(printed == 1, "Dirty cargo box without ASF graphics prints via the base building graphic");
            renderer.BuildingGraphicsDirty = true;
            renderer.DynamicDrawPhaseAt(DrawPhase.EnsureInitialized, default);
            check(initialized == 1, "Dirty cargo box initializes rendering via the base building graphic");
            renderer.BuildingGraphicsDirty = true;
            renderer.DrawAt(default);
            check(drawn == 1, "Dirty cargo box draws via the base building graphic");
        }
        finally
        {
            foreach (var method in methods)
                sandbox.Unpatch(method, HarmonyPatchType.Prefix, sandbox.Id);
        }
    }
    internal static void Integration(Harmony sandbox, Action<bool, string> check)
    {
        foreach (var target in new[] {
            AccessTools.Method(Bridge.Vf("Vehicles.VehicleReservationManager"),"RegisterLister"),
            AccessTools.Method(Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan"),"Track"),
            AccessTools.Method(typeof(Thing), nameof(Thing.GetInspectTabs)),
            AccessTools.Method(Bridge.Ct("AllyStorageSettings"), "TabStore"),
            AccessTools.Method(typeof(AdaptiveStorage.ThingClass),"HasCapacityForThing"),
            AccessTools.Method(typeof(StoreUtility),nameof(StoreUtility.IsGoodStoreCell)),
            AccessTools.Method(typeof(Verse.AI.HaulAIUtility),"HaulToCellStorageJob"),
            AccessTools.PropertyGetter(typeof(AdaptiveStorage.ContentsITab),"DisplaySlider")
        }.Concat(AccessTools.GetDeclaredMethods(typeof(Pawn_CarryTracker))
            .Where(m => m.Name == nameof(Pawn_CarryTracker.TryDropCarriedThing))))
            check(Harmony.GetPatchInfo(target)?.Owners.Contains(Startup.Id) == true, "shelf hook installed: " + target.Name);

        Rendering(sandbox, check);

        // Call the actual VIF gizmo filter. Stub only the presence of the
        // vehicle's open interior and the linked shelf, without starting a game.
        var filter = AccessTools.Method(Bridge.Vif("VehicleInteriorFramework.InteriorCargoLoadingCommands"), "Postfix");
        var open = AccessTools.Method(Bridge.Vif("VehicleInteriorFramework.InteriorCargo"), "TryGetMap");
        var boxed = AccessTools.Method(typeof(CargoRoutes), "Boxed");
        sandbox.Patch(open, prefix: new HarmonyMethod(typeof(CargoBoxChecks), nameof(OpenInterior)));
        sandbox.Patch(boxed, prefix: new HarmonyMethod(typeof(CargoBoxChecks), nameof(BoxState)));
        try
        {
            var pawn = RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn"));
            var original = new List<Gizmo>();
            var args = new object[] { pawn, original };
            linked = true;
            filter.Invoke(null, args);
            check(ReferenceEquals(args[1], original), "linked interior keeps VF Load Cargo and Cancel gizmos");
            linked = false;
            filter.Invoke(null, args);
            check(!ReferenceEquals(args[1], original), "unlinked vehicle keeps native VIF filtering");
            TurretSupply((Pawn)pawn, sandbox, check);
        }
        finally
        {
            sandbox.Unpatch(open, HarmonyPatchType.Prefix, sandbox.Id);
            sandbox.Unpatch(boxed, HarmonyPatchType.Prefix, sandbox.Id);
        }
    }

    internal static void Run(Action<bool, string> check)
    {
        var cell = new IntVec3(3, 0, 2);
        var farCell = new IntVec3(10, 0, 5);
        check(CargoBox.LooseFloorCell(farCell, cell, null, null) && !CargoBox.LooseFloorCell(cell, cell, null, null),
            "Floor collection includes distant loose stacks and skips its own shelf");
        var shelfGroup = (SlotGroup)RuntimeHelpers.GetUninitializedObject(typeof(SlotGroup));
        var stockpile = (Zone_Stockpile)RuntimeHelpers.GetUninitializedObject(typeof(Zone_Stockpile));
        check(!CargoBox.LooseFloorCell(farCell, cell, shelfGroup, null) && !CargoBox.LooseFloorCell(farCell, cell, null, stockpile),
            "Floor collection preserves stacks assigned to shelves and stockpiles");
        check(CargoPlacement.Matches(0, -1, -1, 0, IntVec3.Invalid),
            "Empty legacy cabin accepts its first cargo point");
        check(!CargoPlacement.Matches(0, -1, -1, 42, cell) &&
            !CargoPlacement.Matches(42, 3, 2, 0, IntVec3.Invalid),
            "Stale place and move requests cannot overwrite a changed cabin");
        check(CargoPlacement.Matches(42, 3, 2, 42, cell) &&
            !CargoPlacement.Matches(42, 3, 2, 42, cell + IntVec3.North) &&
            !CargoPlacement.Matches(42, 3, 2, 43, cell),
            "Concurrent moves require the same cargo point and unchanged origin");
        check(CargoPlacement.Inside(1, 1, 7, 5) && CargoPlacement.Inside(5, 3, 7, 5) &&
            !CargoPlacement.Inside(0, 1, 7, 5) && !CargoPlacement.Inside(1, 4, 7, 5) &&
            !CargoPlacement.Inside(int.MaxValue, -1, 7, 5), "Reject hull edges and invalid target coordinates");
        var stack = (FloorStack)RuntimeHelpers.GetUninitializedObject(typeof(FloorStack));
        stack.def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        stack.def.stackLimit = 75;
        stack.stackCount = 25;
        HarmonyLib.AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(stack, (sbyte)-1);
        stack.Position = cell;
        stack.Fail = true;
        try { CargoBox.Relocate(stack, cell + IntVec3.North); }
        catch (InvalidOperationException e) when (e.Message == "test registration failure") { }
        check(stack.Position == cell && stack.Restored == 1 && stack.Removed == 1 && stack.stackCount == 25,
            "A failed shelf registration restores the original position and stack");
        CargoBox.Relocate(stack, cell + IntVec3.North);
        check(stack.Position == cell + IntVec3.North && stack.Restored == 2 && stack.Removed == 2 &&
            stack.stackCount == 25 && stack.holdingOwner == null,
            "Shelf movement re-registers the same physical items without merging");
        check(new[] { 0, 1, 3, 2000, 1000000 }.All(n => CargoBox.GridSlots(n) - n == 1 &&
            checked((CargoBox.GridSlots(n) - n) * 75000) == 75000),
            "Room for another stack at any occupancy without grid multiplication overflow");
        check(CargoBox.ShelfCount(100, 97, 0.5f, 75, false) == 6 &&
            CargoBox.ShelfCount(100, 100, 0.5f, 75, false) == 0 &&
            CargoBox.ShelfCount(150, 100, 0.5f, 75, false) == 75,
            "Exterior hauling respects remaining weight and upgrades, including partial amounts");
        check(CargoBox.ShelfCount(100, 100, 1, 25, true) == 25 &&
            CargoBox.ShelfCount(100, 99, 2, 1, false) == 0 &&
            CargoBox.ShelfCount(100, 100, 0, 10000, false) == 10000,
            "Cabin sorting preserves weight, simultaneous incoming loads recheck it and weightless items fit");
        var steel = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        steel.category = ThingCategory.Item;
        var wood = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        wood.category = ThingCategory.Item;
        var defs = CargoBox.SelectedTypes(new[] { (steel, 30), (wood, 0), (steel, 2), ((ThingDef)null, 1) }).ToArray();
        check(defs.Length == 1 && defs[0] == steel &&
            !CargoBox.SelectedTypes(new[] { (steel, 0) }).Any(), "Load Cargo enables selected types once and leaves unselected and cancelled rows alone");
        var fixture = Definition();
        var haul = (Verse.AI.Job)RuntimeHelpers.GetUninitializedObject(typeof(Verse.AI.Job));
        haul.count = 8;
        haul.haulOpportunisticDuplicates = true;
        check(CargoBox.WithRoom(haul, 0) == null && CargoBox.WithRoom(haul, -1) == null &&
            CargoBox.WithRoom(haul, 3) == haul && haul.count == 3 && !haul.haulOpportunisticDuplicates &&
            CargoBox.WithRoom(haul, 20).count == 3,
            "cargo hauling refuses zero room, caps a partial request and never increases the count");
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = typeof(ThingDef);
        check(fixture.Elements().All(node => type.GetField(node.Name.LocalName, fields) != null) &&
            fixture.Element("building").Elements().All(node =>
                type.GetField("building", fields).FieldType.GetField(node.Name.LocalName, fields) != null),
            "Cargo box XML uses fields present in the installed RimWorld assembly");
        check(fixture.Element("tickerType")?.Value == "Rare" &&
            Enum.TryParse<StoragePriority>(fixture.Element("building")?.Element("defaultStorageSettings")?.Element("priority")?.Value, out var priority) &&
            priority == StoragePriority.Normal && fixture.Element("inspectorTabs")?.Element("li")?.Value == nameof(ITab_Storage),
            "Existing cargo can move on a host tick and outside controls use the normal storage tab");
        check(fixture.Attribute("ParentName")?.Value == "BuildingBase" &&
            fixture.Element("size")?.Value == "(1,1)" &&
            fixture.Element("passability")?.Value == "Standable" &&
            fixture.Element("building")?.Element("isEdifice")?.Value == "true" &&
            fixture.Element("thingClass")?.Value == typeof(CargoBox).FullName &&
            fixture.Element("graphicData")?.Element("texPath")?.Value == "Things/Container/Container" &&
            fixture.Element("comps") == null && fixture.Element("minifiedDef") == null,
            "Cargo box registers a one-cell standable shelf on the edifice grid");
        check(typeof(Building_Storage).IsAssignableFrom(typeof(CargoBox)) &&
            typeof(CargoBox).BaseType.FullName == "AdaptiveStorage.ThingClass" &&
            fixture.Element("surfaceType")?.Value == "Item" &&
            fixture.Element("inspectorTabs")?.Elements().Any(e => e.Value == "ITab_Storage") == true,
            "real Adaptive Storage shelf with standard storage controls");
        check(fixture.Element("building")?.Element("maxItemsInCell")?.Value == int.MaxValue.ToString() &&
            fixture.Element("building")?.Element("storageGroupTag") == null,
            "ASF indexes an unlimited single cell without summing across groups");
        string textures = Path.Combine(Environment.GetEnvironmentVariable("RW_WS"),
            "3184281714", "1.6 Vehicle Framework Integration", "Textures");
        string graphic = fixture.Element("graphicData").Element("texPath").Value;
        check(File.Exists(Path.Combine(textures, graphic + "_south.png")) &&
            File.Exists(Path.Combine(textures, graphic + "_east.png")),
            "VIF supplies the legacy cargo box's south and east sprites");
        check(CargoBox.CanDeposit(25f, 25f), "Cargo box does not charge a staged stack's weight twice");
        check(!CargoBox.CanDeposit(25.01f, 25f), "Cargo box rejects an already overloaded vehicle");
        check(!CargoBox.CanDeposit(float.NaN, 25f) && !CargoBox.CanDeposit(25f, float.PositiveInfinity),
            "Cargo box rejects unknown payload or capacity");
        check(!CargoBox.CurrentStackCount(10, 9) && !CargoBox.CurrentStackCount(10, 11) &&
            !CargoBox.CurrentStackCount(0, 0) && CargoBox.CurrentStackCount(10, 10),
            "Cargo box rejects stale stack sizes and empty transfers");
        check(CargoBox.AllowedOwner(2, 2, false) && !CargoBox.AllowedOwner(3, 2, false) &&
            CargoBox.AllowedOwner(3, 2, true) && CargoBox.AllowedOwner(0, 2, false),
            "Cargo box rejects foreign colony cargo unless CT shares items");
    }
}
