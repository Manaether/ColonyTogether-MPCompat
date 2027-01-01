using System.Runtime.CompilerServices;
using System.Reflection;
using System.Xml.Linq;
using MPCompat_VehicleInteriorFramework;
using Verse;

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
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish) => Removed++;
        public override void SpawnSetup(Map map, bool respawningAfterLoad) => Restored++;
    }

    private sealed class Inventory : ThingOwner<Thing>
    {
        internal bool Reject;
        public override bool TryAdd(Thing item, bool canMergeWithExistingStacks = true) =>
            !Reject && base.TryAdd(item, canMergeWithExistingStacks);
        protected override void NotifyAdded(Thing item) {}
    }

    internal static void Run(Action<bool, string> check)
    {
        var cell = new IntVec3(3, 0, 2);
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
        var owner = new Inventory { Reject = true };
        check(!CargoBox.Store(stack, owner) && stack.Removed == 1 && stack.Restored == 1 &&
            stack.stackCount == 25 && owner.Count == 0, "Failed cargo insertion restores the original floor stack");
        owner.Reject = false;
        check(CargoBox.Store(stack, owner) && stack.Restored == 1 && owner.Count == 1 &&
            owner[0] == stack && stack.holdingOwner == owner && stack.stackCount == 25,
            "Successful cargo insertion preserves stack identity and count");
        check(!CargoBox.Store(stack, owner) && stack.Removed == 2 && owner.Count == 1,
            "Replaying an insertion cannot remove or duplicate a held stack");
        var fixture = Definition();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = typeof(ThingDef);
        check(fixture.Elements().All(node => type.GetField(node.Name.LocalName, fields) != null) &&
            fixture.Element("building").Elements().All(node =>
                type.GetField("building", fields).FieldType.GetField(node.Name.LocalName, fields) != null),
            "Cargo box XML uses fields present in the installed RimWorld assembly");
        check(fixture.Attribute("ParentName")?.Value == "BuildingBase" &&
            fixture.Element("size")?.Value == "(1,1)" &&
            fixture.Element("passability")?.Value == "Standable" &&
            fixture.Element("building")?.Element("isEdifice")?.Value == "false" &&
            fixture.Element("thingClass")?.Value == typeof(CargoBox).FullName &&
            fixture.Element("graphicData")?.Element("texPath")?.Value == "Things/Container/Container" &&
            fixture.Element("comps") == null && fixture.Element("minifiedDef") == null,
            "Cargo box is a one-cell standable access fixture using VIF art without a separate container");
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
