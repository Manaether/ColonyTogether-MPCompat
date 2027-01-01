using System.Xml;
using HarmonyLib;
using Verse;

internal static class LayoutChecks
{
    internal static void Run(string workshop, Action<bool,string> check)
    {
        const string comp = "comps/li[@Class='RVwithPD.CompProperties_RVwitPD']";
        var defs = new XmlDocument();
        defs.LoadXml("<Defs/>");
        foreach (string dir in new[] { "3014906877/1.7/Defs", "3047892432/1.6/Defs", "3302208420/1.6/Defs" })
            foreach (string path in Directory.EnumerateFiles(Path.Combine(workshop, dir), "*.xml", SearchOption.AllDirectories))
            {
                var xml = new XmlDocument();
                xml.Load(path);
                foreach (XmlNode vehicle in xml.SelectNodes("Defs/Vehicles.VehicleDef[defName]"))
                    defs.DocumentElement.AppendChild(defs.ImportNode(vehicle, true));
            }
        check(defs.DocumentElement.ChildNodes.Count == 36, "reviewed 36 VVE base and Tier 3 vehicles");
        var vif = Path.Combine(workshop, "3184281714/1.6 Vehicle Framework Integration");
        var native = new XmlDocument();
        native.Load(Path.Combine(vif, "Patches/VVECompatibility.xml"));
        var trawler = native.SelectSingleNode("//match[@Class='PatchOperationAdd' and contains(xpath, 'VVE_Trawler') and contains(xpath, '/comps')]");
        Add(trawler).Apply(defs);
        native.Load(Path.Combine(vif, "Defs/RV.xml"));
        check(Size(native, "RVwithPD") == "11x7" && Size(defs, "VVE_Trawler") == "7x7", "native RV and Trawler sizes");

        var xmlPatch = new XmlDocument();
        xmlPatch.Load(Path.Combine(AppContext.BaseDirectory, "../../../../Patches/VehicleInteriors.xml"));
        check(xmlPatch.SelectSingleNode("Patch/Operation/mods/li").InnerText == "Vehicle Interior Framework", "patch mod name");
        var ops = xmlPatch.SelectNodes("Patch/Operation/match/operations/li");
        void Apply()
        {
            foreach (XmlNode op in ops)
            {
                var condition = new PatchOperationConditional();
                AccessTools.Field(typeof(PatchOperationPathed), "xpath").SetValue(condition, op["xpath"].InnerText);
                AccessTools.Field(typeof(PatchOperationConditional), "match").SetValue(condition, Add(op["match"]));
                if (!condition.Apply(defs)) throw new Exception(op.OuterXml);
            }
        }

        Apply();
        HullChecks.Run(check, defs, native);
        check(Size(defs, "VVE_Trawler") == "7x7", "native Trawler unchanged");
        string[] excluded = { "Dirtbike", "Charley", "Dinghy", "Frog", "Warbird" };
        check(excluded.All(name => Size(defs, "VVE_" + name) == null), "five excluded models");
        check(defs.SelectNodes("Defs/Vehicles.VehicleDef[" + comp + "]").Count == 31, "30 new models plus Trawler");
        var first = defs.OuterXml;
        Apply();
        check(defs.OuterXml == first, "reapplying never adds a second interior");
        var mule = defs.SelectSingleNode("Defs/Vehicles.VehicleDef[defName='VVE_Mule']/" + comp);
        mule["mapWidth"].InnerText = "9";
        Apply();
        check(mule["mapWidth"].InnerText == "9" && mule.ParentNode.SelectNodes("li[@Class='RVwithPD.CompProperties_RVwitPD']").Count == 1, "preserve a preexisting custom layout");

        static string Size(XmlDocument doc, string model)
        {
            var node = doc.SelectSingleNode($"Defs/Vehicles.VehicleDef[defName='{model}']/" + comp);
            return node == null ? null : node["mapWidth"].InnerText + "x" + node["mapHeight"].InnerText;
        }
    }

    private static PatchOperationAdd Add(XmlNode node)
    {
        var add = new PatchOperationAdd();
        AccessTools.Field(typeof(PatchOperationPathed), "xpath").SetValue(add, node["xpath"].InnerText);
        object value = new XmlContainer();
        AccessTools.Field(typeof(XmlContainer), "node").SetValue(value, node["value"]);
        AccessTools.Field(typeof(PatchOperationAdd), "value").SetValue(add, value);
        return add;
    }
}
