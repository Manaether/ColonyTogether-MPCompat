using System.Xml;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using Verse;

internal static class HullChecks
{
    // Standard floor plans must work even when someone is using the cab or cargo box.
    private static bool HasClearAisles(Layout layout)
    {
        var open = new HashSet<IntVec3>();
        for (int z = 1; z <= layout.Height; z++)
            for (int x = 1; x <= layout.Width; x++)
            {
                var cell = new IntVec3(x, 0, z);
                if (cell != layout.Cab && cell != layout.Box && !layout.Walls.Contains(cell))
                    open.Add(cell);
            }
        var pending = new Queue<IntVec3>();
        if (!open.Remove(layout.Door)) return false;
        pending.Enqueue(layout.Door);
        bool cabAccessible = false;
        bool transferSpace = false;
        var directions = new[] { IntVec3.North, IntVec3.South, IntVec3.East, IntVec3.West };
        while (pending.TryDequeue(out var cell))
        {
            foreach (var dir in directions)
            {
                var next = cell + dir;
                if (next == layout.Cab) cabAccessible = true;
                if (next == layout.Box && cell != layout.Door) transferSpace = true;
                if (open.Remove(next)) pending.Enqueue(next);
            }
        }
        return open.Count == 0 && cabAccessible && transferSpace;
    }

    // Shipped interiors are open rooms or two rectangles with a single connecting aisle.
    // Custom VIF plans can continue to use other shapes.
    private static bool RectangularRooms(Layout layout)
    {
        if (layout.Walls.Count == 0) return true;
        int divider = layout.Walls[0].x;
        return divider >= 3 && divider <= layout.Width - 2 &&
            layout.Walls.Count == layout.Height - 1 &&
            layout.Walls.All(cell => cell.x == divider && cell.z != layout.Cab.z) &&
            layout.Box.x < divider && layout.Door.x < divider;
    }

    internal static void Run(Action<bool,string> check, XmlDocument defs, XmlDocument rv)
    {
        check(Layout.TryParse(new[] { "B..#", "D..C", "...#" }, out var example), "parse tapered hull");
        check(example.DoorWall == new IntVec3(0,0,2) && example.CabTarget == new IntVec3(5,0,2)
            && example.Box == new IntVec3(1,0,3), "convert top-down rows to native wall and floor coordinates");
        check(Layout.TryParse(new[] { ".B.C", ".D.." }, out var side) && side.DoorWall == new IntVec3(2,0,0), "side entry");
        check(!Layout.TryParse(new[] { "B....", "D..C.", "....." }, out _),
            "reject a freestanding seat off center");
        check(!Layout.TryParse(new[] { "B...", "DC..", "...." }, out _),
            "reject a freestanding seat left of the native map center");
        check(Layout.TryParse(new[] { "B....", "D.C..", "....." }, out var odd) &&
            odd.CabTarget == new IntVec3(3, 0, 2), "odd dimensions keep the unique center");
        check(Layout.TryParse(new[] { "B...", "..C.", "D...", "...." }, out var even) &&
            even.CabTarget == new IntVec3(3, 0, 3), "even dimensions use the native map center");
        foreach (var rows in new[] {
            new[] { "DBC","###" }, new[] { "D..C", ".#.B", "#.##" }, new[] { "BD.C", "...." },
            new[] { "D..C", ".B.B" }, new[] { "D..C", ".B" }, new[] { "D..C", ".B.!" },
            new[] { "D..C", "...." }, new[] { "D..C", "B###", "####", "...." } })
            check(!Layout.TryParse(rows, out _), "refuse unsafe hull " + string.Join("/", rows));

        var data = new XmlDocument();
        data.Load(Path.Combine(AppContext.BaseDirectory, "../../../../Defs/VehicleLayouts.xml"));
        var names = new HashSet<string>();
        var mounting = AccessTools.Method(Bridge.Vif("SimplePortalLib.InteriorFixtureMounting"), "InsideCellFor");
        foreach (XmlNode entry in data.DocumentElement.SelectNodes("MPCompat_VehicleInteriorFramework.VehicleLayoutDef"))
        {
            string model = entry["vehicle"].InnerText;
            var rows = entry["rows"].ChildNodes.OfType<XmlElement>().Select(x => x.InnerText).ToArray();
            if (!names.Add(model) || entry["defName"].InnerText != "AEVIF_" + model ||
                !Layout.TryParse(rows, out var layout)) throw new Exception("Invalid plan " + model);
            check(HasClearAisles(layout), model + " floor reachable without crossing the cab or cargo box");
            check(RectangularRooms(layout), model + " uses whole rectangular rooms with no missing corners");
            var expectedSize = model switch
            {
                "VVE_BangBus" or "VVE_Roadrunner" or "VVE_Tango" or "VVE_Nomad" => (7, 5),
                "VVE_Bunsen" or "VVE_Highwayman" or "VVE_Mule" or "VVE_Wagon" => (6, 4),
                "VVE_Prowler" or "VVE_Traveller" => (4, 4),
                "VVE_Roadkill" => (5, 4),
                "VVE_Scytheman" or "VVE_Bulldog" or "VVE_Springbok" => (7, 4),
                "VVE_Toad" or "VVE_Mosquito" or "VVE_Lightning" => (6, 5),
                "VVE_Smuggler" => (8, 4),
                "VVE_Snatcher" or "VVE_Marshal" or "VVE_Udar" => (8, 5),
                "VVE_Trawler" => (7, 7),
                "VVE_Wisent" or "VVE_Badger" => (8, 6),
                "VVE_BigRig" => (12, 8),
                "VVE_Burya" or "VVE_Louie" or "VVE_Paladin" => (9, 6),
                "VVE_Cherokee" => (14, 8),
                "VVE_Goliath" => (9, 9),
                "VVE_Hermano" => (10, 7),
                "RVwithPD" => (11, 7),
                _ => throw new Exception("Unreviewed vehicle size " + model)
            };
            check((layout.Width, layout.Height) == expectedSize, model + " default cabin dimensions");
            if (model == "VVE_Roadrunner")
                check(layout.Walls.Count == 4 && layout.Walls.All(cell => cell.x == 5),
                    "Roadrunner has a rectangular 4 × 5 bed and 2 × 5 cab with one connecting tile");
            var file = model == "RVwithPD" ? rv : defs;
            var comp = file.SelectSingleNode($"Defs/Vehicles.VehicleDef[defName='{model}']/comps/li[@Class='RVwithPD.CompProperties_RVwitPD']");
            check(comp != null && comp["mapWidth"].InnerText == layout.Width.ToString() &&
                comp["mapHeight"].InnerText == layout.Height.ToString(), model + " matches actual VIF dimensions");
            var map = (Map)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Map));
            var info = (MapInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MapInfo));
            AccessTools.Field(typeof(MapInfo), "sizeInt").SetValue(info, new IntVec3(layout.Width + 2,1,layout.Height + 2));
            AccessTools.Field(typeof(Map), "info").SetValue(map, info);
            IntVec3 Inside(IntVec3 wall) => (IntVec3)mounting.Invoke(null,new object[]{wall,map});
            if (model == "VVE_Goliath")
                check(layout.Cab == map.Center && layout.Cab.x * 2 == layout.Width + 1
                    && layout.Cab.z * 2 == layout.Height + 1
                    && layout.CabTarget == layout.Cab, "Goliath uses its center floor tile directly for the driver");
            else
                check(layout.Cab.x == layout.Width && layout.CabTarget == layout.Cab + IntVec3.East,
                    model + " keeps its right-wall cab mount");
            check(Inside(layout.DoorWall) == layout.Door && Inside(layout.CabTarget) == layout.Cab,
                model + " native portal and cab mount on accessible cells");
            var original = (CompProperties)Activator.CreateInstance(Bridge.Vif("RVwithPD.CompProperties_RVwitPD"));
            int Value(CompProperties props, string name) => (int)AccessTools.Field(props.GetType(), name).GetValue(props);
            var copy = Hull.WithFixtures(original, layout);
            check(copy != original && Value(original,"exitX") == -1 && Value(original,"cabAccessX") == -1 &&
                Value(copy,"exitX") == layout.DoorWall.x && Value(copy,"exitZ") == layout.DoorWall.z &&
                Value(copy,"cabAccessX") == layout.CabTarget.x && Value(copy,"cabAccessZ") == layout.CabTarget.z,
                model + " mounts are local to the newly generated vehicle");
        }
        check(names.Count == 32, "all 32 supported layouts");
    }
}
