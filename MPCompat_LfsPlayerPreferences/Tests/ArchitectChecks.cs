using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;
using System.Xml.Linq;
using HarmonyLib;

internal static class ArchitectChecks
{
    private static readonly List<ModContentPack> packs = new();
    public static bool Mods(ref List<ModContentPack> __result) { __result = packs; return false; }
    internal static void Run(Assembly architect, string repo, Action<bool, string> check)
    {
        Type Lfs(string type) => architect.GetType("UIRethemed.Architect." + type, true)!;
        Type filter = Lfs("ArchitectFilter"), entry = Lfs("Entry");
        var path = Path.Combine(repo, "MPCompat_LfsPlayerPreferences/Common/ArchitectGroups.xml");
        var map = XDocument.Load(path).Root!;
        var keys = map.Elements().SelectMany(g => g.Elements()).Select(x => x.Name + ":" + x.Value).ToList();
        check(keys.Count > 900 && keys.Distinct().Count() == keys.Count, "assignment file has unique building and order keys");
        var patch = typeof(MPCompat_LfsPlayerPreferences.Startup).Assembly.GetType("MPCompat_LfsPlayerPreferences.ArchitectSections");
        check(patch != null, "functional sections available");
        var h = new Harmony("mpcompat.lfs.playerpreferences.architect");
        var pack = (ModContentPack)RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
        AccessTools.Field(typeof(ModContentPack), "packageIdInt").SetValue(pack, "mpcompat.lfs.playerpreferences");
        AccessTools.Field(typeof(ModContentPack), "rootDirInt").SetValue(pack, new DirectoryInfo(Path.Combine(repo, "MPCompat_LfsPlayerPreferences")));
        packs.Add(pack);
        h.Patch(AccessTools.PropertyGetter(typeof(LoadedModManager), "RunningModsListForReading"),
            prefix: new HarmonyMethod(typeof(ArchitectChecks), nameof(Mods)));
        RuntimeHelpers.RunClassConstructor(patch!.TypeHandle);
        check(AccessTools.Field(patch, "adapter").GetValue(null) != null, "startup found packaged mapping through the mod root");
        var split = AccessTools.Method(filter, "Split");
        check(Harmony.GetPatchInfo(split).Owners.Contains(h.Id), "installed on native LFS section builder");
        check(Harmony.GetPatchInfo(AccessTools.Method(Lfs("DesignatorGrid"), "Draw")).Owners.Contains(h.Id), "subcategories available on grid");
        FieldInfo Field(string key) => AccessTools.Field(filter, key);
        void Set(string key, object value) => Field(key).SetValue(null, value);
        IList List(string key) => (IList)Field(key).GetValue(null)!;
        object Card(string key)
        {
            var card = Activator.CreateInstance(entry, true)!;
            AccessTools.Field(entry, "key").SetValue(card, key);
            return card;
        }
        var state = Activator.CreateInstance(Lfs("SortState"), true)!;
        Set("sorting", state);
        Set("view", "Production");
        var stove = Card("def:ElectricStove");
        var butcher = Card("def:TableButcher");
        var stone = Card("def:TableStonecutter");
        var extra = Card("def:UnknownModBench");
        var fab = Card("def:FabricationBench");
        var orders = List("orders");
        var order = Card("type:RimWorld.Designator_Deconstruct");
        orders.Add(order);
        var favourites = ListOfFavourites();
        HashSet<string> ListOfFavourites() => (HashSet<string>)Field("favourites").GetValue(null)!;
        favourites.Add("def:TableButcher");
        var sections = List("sections");
        var title = AccessTools.Field(Lfs("Section"), "title");
        var entries = AccessTools.Field(Lfs("Section"), "entries");
        IEnumerable<object> Cards(object section) => ((IList)entries.GetValue(section)!).Cast<object>();
        IEnumerable<object> Visible() => sections.Cast<object>().SelectMany(Cards);
        string? Heading(object section) => (string?)title.GetValue(section);
        void Build(params object[] cards)
        {
            var found = List("found");
            found.Clear();
            foreach (var card in cards) found.Add(card);
            split.Invoke(null, null);
        }
        var all = map.Elements().SelectMany(group => group.Elements().Select(item => Card(
            (item.Name.LocalName switch { "Order" => "type:", "Dropdown" => "group:", _ => "def:" }) + item.Value))).ToArray();
        Build(all);
        check(sections.Count == map.Elements().Count() && Visible().ToHashSet().SetEquals(all)
            && Visible().Count() == all.Length, "every mapped building, order and dropdown is represented exactly once");
        Build(Card("group:DMS_Turrets"), stove);
        check(sections.Count == 2 && sections.Cast<object>().Any(s => Heading(s) == "Weapons"), "stable dropdown assignment");
        var realCard = Activator.CreateInstance(entry, true)!;
        var build = (Designator_Build)RuntimeHelpers.GetUninitializedObject(typeof(Designator_Build));
        var stoveDef = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        stoveDef.defName = "ElectricStove";
        AccessTools.Field(typeof(Designator_Build), "entDef").SetValue(build, stoveDef);
        AccessTools.Field(entry, "designator").SetValue(realCard, build);
        Build(realCard, stone);
        check(sections.Cast<object>().Any(s => Heading(s) == "Cooking" && Cards(s).Single() == realCard), "real LFS building key resolves without replacing command");
        var test = new[] { fab, stove, extra, stone, butcher };
        Build(test);
        check(sections.Count == 4 && Visible().Count() == 5 && test.All(x => Visible().Count(y => x == y) == 1), "each visible card occurs exactly once");
        check(Cards(sections.Cast<object>().Single(s => Heading(s) == "Cooking")).SequenceEqual(new[] { stove, butcher }), "cooking retains native card identity and sorting");
        check(Heading(sections[sections.Count - 1]!) == "Other" && Visible().Last() == extra, "new mod card remains available");
        check(orders.Count == 1 && orders[0] == order, "native separate order column untouched");
        var warmed = List("pool").Count;
        for (int i = 0; i < 30; i++) Build(test);
        check(Visible().Count() == 5 && List("pool").Count == warmed, "repeated splits reuse native sections");
        var select = AccessTools.Method(patch, "Select");
        select.Invoke(null, new object[] { "Ferny_Kitchen" });
        Build(test);
        check(Visible().SequenceEqual(new[] { stove, butcher }) && (int)Field("shownCount").GetValue(null)! == 2, "select only Cooking");
        var region = new object[] { new UnityEngine.Rect(0, 0, 145, 90) };
        AccessTools.Method(patch, "Bar").Invoke(null, region);
        Build(test);
        check(Visible().Count() == 5, "a narrow grid never strands a hidden selection");
        select.Invoke(null, new object[] { "Ferny_Kitchen" });
        Build(test);
        select.Invoke(null, new object?[] { null });
        Build(test);
        check(Visible().Count() == 5, "All restores every entry");
        select.Invoke(null, new object[] { "Ferny_Kitchen" });
        Build(fab, stone);
        check(Visible().Count() == 2, "empty selection resets");
        Build(test);
        select.Invoke(null, new object[] { "Ferny_Kitchen" });
        Set("view", "*Favourites");
        Build(test);
        check(sections.Count == 1 && Visible().SequenceEqual(test) && favourites.SetEquals(new[] { "def:TableButcher" }), "favourites are opaque and preserve order");
        Set("view", "Production");
        Set("search", "steel");
        Build(test);
        check(sections.Count == 1 && Visible().SequenceEqual(test), "native search preserved");
        Set("search", "");
        Set("materialView", true);
        Build(test);
        check(sections.Count == 1 && Visible().SequenceEqual(test), "native material list preserved");
        Set("materialView", false);
        var groupBy = AccessTools.Field(state.GetType(), "groupBy");
        groupBy.SetValue(state, Enum.Parse(groupBy.FieldType, "None"));
        Build(test);
        check(sections.Count == 1 && Visible().SequenceEqual(test), "explicit LFS grouping choice wins");
        groupBy.SetValue(state, Enum.Parse(groupBy.FieldType, "Auto"));
        Set("view", "Structure");
        Build(Card("def:Wall"), Card("def:Door"));
        check(sections.Count == 2 && Visible().Count() == 2, "walls and doors separated");
        Set("view", "Orders");
        Build(order, Card("type:RimWorld.Designator_Mine"), Card("type:RimWorld.Designator_Hunt"), Card("type:RimWorld.Designator_NewOrder"));
        check(sections.Count >= 3 && Visible().Count() == 4, "orders grouped with unmatched command retained");
        Set("view", "Zone");
        Build(Card("type:RimWorld.Designator_AreaBuildRoof"), Card("type:RimWorld.Designator_ZoneAdd_Growing"));
        check(sections.Count == 2 && Visible().Count() == 2, "zones and roofing commands grouped");
        Set("view", "Furniture");
        Build(Card("def:Bed"), Card("def:StandingLamp"), Card("def:Stool"));
        check(sections.Count == 3 && Visible().Count() == 3, "bedroom, lighting and seating");
        Build(extra);
        check(sections.Count == 1 && Visible().Single() == extra, "unknown-only views use native layout");
        Build();
        check(sections.Count == 0, "no empty headings");
        var invalid = Path.GetTempFileName();
        try
        {
            File.WriteAllText(invalid, "<ArchitectGroups version=\"1\"><Group id=\"a\" label=\"A\"><Build>Wall</Build><Build>Wall</Build></Group></ArchitectGroups>");
            bool rejected = false;
            try { AccessTools.Method(patch, "ReadGroups").Invoke(null, new object[] { invalid }); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { rejected = true; }
            check(rejected, "duplicate assignments refused");
        }
        finally { File.Delete(invalid); }
        h.UnpatchAll(h.Id);
    }
}
