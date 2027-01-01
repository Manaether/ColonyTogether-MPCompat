using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using MPCompat_MultiplayerSaveOptimization;
using Verse;

internal static class RoundTrip
{
    // Only the ranch subtree enters the scratch harness. Never rewrite the input.
    private static (XElement Ranch, int[] Maps, int Next) Read(string file)
    {
        if (file == null)
        {
            XElement Group(int map) => new("li", new XElement("map", map), new XElement("group", 2),
                new XElement("configs", new XElement("li", new XElement("animal","TestSpecies"))));
            return (new XElement("ctRanch", new XElement("partitions", Group(1), Group(7), Group(8))), new[]{1}, 9);
        }
        using var input = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null });
        XElement ranch = null;
        int next = -1;
        var maps = new List<int>();
        var path = new string[128];
        while (input.Read())
        {
            if (input.NodeType != XmlNodeType.Element) continue;
            int d = input.Depth;
            if (d >= path.Length) continue;
            path[d] = input.Name;
            if (d == 3 && path[2] == "uniqueIDsManager" && input.Name == "nextMapID")
                next = int.Parse(input.ReadString());
            if (d == 4 && path[2] == "maps" && path[3] == "li" && input.Name == "uniqueID")
                maps.Add(int.Parse(input.ReadString()));
            if (d == 4 && path[2] == "components" && path[3] == "li" && input.Name == "ctRanch")
            {
                using var subtree = input.ReadSubtree();
                ranch = XElement.Load(subtree);
            }
        }
        if (next <= 0 || maps.Count == 0 || ranch == null) throw new Exception("Missing maps, next ID or ctRanch");
        return (ranch, maps.ToArray(), next);
    }

    internal static void Run(Assembly ct, string file, Action<bool,string> check)
    {
        var (xml, ids, next) = Read(file);
        foreach (var name in xml.Descendants("animal").Select(x => x.Value).Distinct())
            DefDatabase<ThingDef>.Add(new ThingDef { defName=name, category=ThingCategory.Pawn, thingClass=typeof(Pawn),
                race=new RaceProperties { intelligence=Intelligence.Animal } });
        var data = ct.GetType("ColonyTogether.RanchData",true);
        var parts = data.GetField("Partitions");
        var type = ct.GetType("ColonyTogether.RanchPartition",true);
        var configs = type.GetField("Configs");
        string Temp(string name) => Path.Combine(ProbeSession.Folder, name);
        IExposable Load(string source)
        {
            var obj = (IExposable)Activator.CreateInstance(data);
            Scribe.loader.InitLoading(source);
            obj.ExposeData();
            Scribe.loader.FinalizeLoading();
            return obj;
        }
        long Save(IExposable obj, string name)
        {
            var timer = Stopwatch.StartNew();
            Scribe.saver.InitSaving(Temp(name), "ctRanch");
            obj.ExposeData();
            Scribe.saver.FinalizeSaving();
            long size = new FileInfo(Temp(name)).Length;
            Console.WriteLine($"Ranch {name}: {size} bytes, {timer.ElapsedMilliseconds} ms");
            return size;
        }
        xml.Save(Temp("input.xml"));
        var obj = Load(Temp("input.xml"));
        var rows = (IList)parts.GetValue(obj);
        int before = rows.Count;
        check(before == xml.Element("partitions").Elements().Count() &&
            rows.Cast<object>().Sum(r => ((IList)configs.GetValue(r)).Count) == xml.Descendants("animal").Count(),
            "vanilla Scribe reads all existing partitions and species with CT 0.64");
        long oldSize = Save(obj, "before.xml");
        int removed = RanchStore.Compact(rows, ids, next);
        long newSize = Save(obj, "after.xml");
        Console.WriteLine($"Ranch cleanup {before} -> {rows.Count}, {removed} removed.");
        var copy = Load(Temp("after.xml"));
        var retained = (IList)parts.GetValue(copy);
        check(retained.Count == rows.Count && RanchStore.Compact(retained, ids, next) == 0, "compact XML reloads without another removal");
        check(removed == 0 || newSize < oldSize, "omitting stale defaults reduces serialized bytes");
        var original = XElement.Load(Temp("before.xml")).Element("partitions");
        var result = XElement.Load(Temp("after.xml")).Element("partitions");
        var expected = original.Elements().Where(p => {
            int id = (int?)p.Element("map") ?? 0;
            return ids.Contains(id) || id >= next || id < 0 || ((int?)p.Element("group") ?? 0) <= 0 ||
                !p.Descendants("configs").Elements().Any() ||
                p.Descendants("configs").Elements().Elements().Any(e => e.Name != "animal");
        }).ToArray();
        check(result.Elements().Count() == expected.Length && result.Elements().Zip(expected).All(pair =>
            XNode.DeepEquals(pair.First, pair.Second)), "surviving groups and settings retain their original serialized values");
        if (file == null)
        {
            var limit = new XElement("maxMalesYoung", 0);
            xml.Element("partitions").Elements().Last().Element("configs").Element("li").Add(limit);
            xml.Save(Temp("custom.xml"));
            var custom = Load(Temp("custom.xml"));
            var policies = (IList)parts.GetValue(custom);
            check(RanchStore.Compact(policies, ids, next)==1 && policies.Count==2,"an old map with a customized zero limit is retained");
            Save(custom, "roundtrip.xml");
            var reloaded = (IList)parts.GetValue(Load(Temp("roundtrip.xml")));
            check(((List<AutoSlaughterConfig>)configs.GetValue(reloaded[1])).Single().maxMalesYoung==0,
                "custom limit survives save and reload");
        }
    }
}
