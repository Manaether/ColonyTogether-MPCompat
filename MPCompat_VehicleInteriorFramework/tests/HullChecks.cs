using System.Xml;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using Verse;

internal static class HullChecks
{
    internal static void Run(Action<bool,string> check, XmlDocument defs, XmlDocument rv)
    {
        check(Layout.TryParse(new[] { "B..#", "D..C", "...#" }, out var example), "parse tapered hull");
        check(example.DoorWall == new IntVec3(0,0,2) && example.CabWall == new IntVec3(5,0,2)
            && example.Box == new IntVec3(1,0,3), "convert top-down rows to native wall and floor coordinates");
        check(Layout.TryParse(new[] { ".B.C", ".D.." }, out var side) && side.DoorWall == new IntVec3(2,0,0), "side entry");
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
            var file = model == "RVwithPD" ? rv : defs;
            var comp = file.SelectSingleNode($"Defs/Vehicles.VehicleDef[defName='{model}']/comps/li[@Class='RVwithPD.CompProperties_RVwitPD']");
            check(comp != null && comp["mapWidth"].InnerText == layout.Width.ToString() &&
                comp["mapHeight"].InnerText == layout.Height.ToString(), model + " matches actual VIF dimensions");
            var map = (Map)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Map));
            var info = (MapInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MapInfo));
            AccessTools.Field(typeof(MapInfo), "sizeInt").SetValue(info, new IntVec3(layout.Width + 2,1,layout.Height + 2));
            AccessTools.Field(typeof(Map), "info").SetValue(map, info);
            IntVec3 Inside(IntVec3 wall) => (IntVec3)mounting.Invoke(null,new object[]{wall,map});
            check(Inside(layout.DoorWall) == layout.Door && Inside(layout.CabWall) == layout.Cab,
                model + " native portal and cab mount on accessible cells");
            var original = (CompProperties)Activator.CreateInstance(Bridge.Vif("RVwithPD.CompProperties_RVwitPD"));
            int Value(CompProperties props, string name) => (int)AccessTools.Field(props.GetType(), name).GetValue(props);
            var copy = Hull.WithFixtures(original, layout);
            check(copy != original && Value(original,"exitX") == -1 && Value(original,"cabAccessX") == -1 &&
                Value(copy,"exitX") == layout.DoorWall.x && Value(copy,"exitZ") == layout.DoorWall.z &&
                Value(copy,"cabAccessX") == layout.CabWall.x && Value(copy,"cabAccessZ") == layout.CabWall.z,
                model + " mounts are local to the newly generated vehicle");
        }
        check(names.Count == 32, "all 32 supported layouts");
    }
}
