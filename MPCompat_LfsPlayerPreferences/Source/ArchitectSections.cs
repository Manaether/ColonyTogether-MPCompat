using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MPCompat_LfsPlayerPreferences;

// A display-only adapter. LFS has already filtered visibility, built its command
// objects and split off the orders column when Split returns.
[StaticConstructorOnStartup]
internal static class ArchitectSections
{
    private const string Package = "mpcompat.lfs.playerpreferences";
    private static readonly Guid Reviewed = new("b416e2cf-ab4f-45d5-a4fd-05b6f89220aa");
    private static Adapter adapter;

    static ArchitectSections()
    {
        try
        {
            var pack = LoadedModManager.RunningModsListForReading.FirstOrDefault(m =>
                string.Equals(m.PackageId, Package, StringComparison.OrdinalIgnoreCase));
            if (pack == null) return;
            var architect = AccessTools.TypeByName("UIRethemed.Architect.ArchitectFilter")?.Assembly;
            if (architect == null) return;
            var harmony = new Harmony(Package + ".architect");
            try
            {
                Install(harmony, architect, Path.Combine(pack.RootDir, "Common", "ArchitectGroups.xml"));
            }
            catch
            {
                harmony.UnpatchAll(harmony.Id);
                throw;
            }
        }
        catch (Exception ex)
        {
            Log.Warning("[LFS Player Preferences] Architect groups unavailable. " + ex.Message);
        }
    }

    internal static void Install(Harmony harmony, Assembly architect, string path)
    {
        if (architect.ManifestModule.ModuleVersionId != Reviewed)
            throw new NotSupportedException("Unreviewed LFS Architect build.");
        var ready = new Adapter(architect, path);
        harmony.Patch(ready.Split, postfix: new HarmonyMethod(typeof(ArchitectSections), nameof(Group)));
        harmony.Patch(ready.Draw, prefix: new HarmonyMethod(typeof(ArchitectSections), nameof(Bar)));
        adapter = ready;
    }

    private static void Group()
    {
        try { adapter?.Group(); }
        catch (Exception error) { Disable(error); }
    }

    private static void Bar(ref Rect __0)
    {
        try { adapter?.Bar(ref __0); }
        catch (Exception error) { Disable(error); }
    }

    private static void Select(string id) => adapter?.Select(id);

    private static void Disable(Exception error)
    {
        var old = adapter;
        adapter = null;
        old?.Dirty();
        Log.Warning("[LFS Player Preferences] Restoring native Architect view. " + error);
    }

    private sealed record Category(string Id, string Label, int Rank);
    private sealed record Choice(Category Category, string Caption);
    private static readonly Category Other = new("__other", "Other", int.MaxValue);

    private static Dictionary<string, Category> ReadGroups(string path)
    {
        using var reader = XmlReader.Create(path, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 2_000_000
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != "ArchitectGroups" || (string)root.Attribute("version") != "1")
            throw new InvalidDataException("Invalid ArchitectGroups version");
        var result = new Dictionary<string, Category>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal) { Other.Id };
        foreach (var group in root.Elements())
        {
            string id = (string)group.Attribute("id"), label = (string)group.Attribute("label");
            if (group.Name != "Group" || string.IsNullOrWhiteSpace(id) || !ids.Add(id) ||
                string.IsNullOrWhiteSpace(label) || label.Length > 64 || label.Contains('<'))
                throw new InvalidDataException("Invalid group " + id);
            var category = new Category(id, label, ids.Count);
            foreach (var item in group.Elements())
            {
                string prefix = item.Name.LocalName switch
                {
                    "Build" => "def:",
                    "Order" => "type:",
                    "Dropdown" => "group:",
                    _ => throw new InvalidDataException("Unknown assignment type " + item.Name)
                };
                var key = item.Value.Trim();
                if (item.HasElements || key.Length == 0 || !result.TryAdd(prefix + key, category))
                    throw new InvalidDataException("Invalid or repeated assignment " + key);
            }
        }
        if (result.Count == 0) throw new InvalidDataException("No Architect assignments");
        return result;
    }

    private sealed class Adapter
    {
        internal readonly MethodInfo Split, Draw;
        internal readonly Action Dirty;
        private readonly Action scrollTop;
        private readonly Func<bool> searching, favourites, mirrored;
        private readonly MethodInfo newSection, keyOf;
        private readonly FieldInfo view, sorting, groupBy, materialView, shownCount, entries, designator;
        private readonly IList found, sections, pool;
        private readonly Dictionary<string, Category> assignments;
        private readonly List<Choice> choices = new();
        private string current, selected;
        private int page;

        internal Adapter(Assembly assembly, string path)
        {
            assignments = ReadGroups(path);
            Type Lfs(string name) => assembly.GetType("UIRethemed.Architect." + name, true);
            var filter = Lfs("ArchitectFilter");
            var grid = Lfs("DesignatorGrid");
            FieldInfo Field(Type owner, string name) =>
                AccessTools.DeclaredField(owner, name) ?? throw new MissingFieldException(owner.FullName, name);
            MethodInfo Method(Type owner, string name) =>
                AccessTools.DeclaredMethod(owner, name) ?? throw new MissingMethodException(owner.FullName, name);
            IList List(string name) => (IList)Field(filter, name).GetValue(null);
            Split = Method(filter, "Split");
            Draw = Method(grid, "Draw");
            Dirty = Method(filter, "SetDirty").CreateDelegate<Action>();
            scrollTop = Method(grid, "ScrollToTop").CreateDelegate<Action>();
            searching = Method(filter, "get_Searching").CreateDelegate<Func<bool>>();
            favourites = Method(filter, "get_Favourites").CreateDelegate<Func<bool>>();
            mirrored = Method(Lfs("MenuTree"), "get_Mirrored").CreateDelegate<Func<bool>>();
            newSection = Method(filter, "NewSection");
            keyOf = Method(Lfs("Entry"), "get_Key");
            designator = Field(Lfs("Entry"), "designator");
            entries = Field(Lfs("Section"), "entries");
            view = Field(filter, "view");
            materialView = Field(filter, "materialView");
            sorting = Field(filter, "sorting");
            groupBy = Field(Lfs("SortState"), "groupBy");
            shownCount = Field(filter, "shownCount");
            found = List("found");
            sections = List("sections");
            pool = List("pool");
        }

        private Category Resolve(object entry)
        {
            if (assignments.TryGetValue((string)keyOf.Invoke(entry, null), out var known)) return known;
            // Collapsed dropdowns stay a single real LFS command. Do not follow
            // the active member, which changes when another material is selected.
            if (designator.GetValue(entry) is Designator_Dropdown dropdown)
            {
                Category shared = null;
                foreach (var child in dropdown.Elements)
                {
                    if (child is not Designator_Build build || build.PlacingDef == null ||
                        !assignments.TryGetValue("def:" + build.PlacingDef.defName, out var match)) continue;
                    if (shared != null && shared != match) return Other;
                    shared = match;
                }
                return shared ?? Other;
            }
            return Other;
        }

        private void Reset(string key)
        {
            current = key;
            selected = null;
            page = 0;
        }

        internal void Group()
        {
            choices.Clear();
            string key = (string)view.GetValue(null);
            var sort = sorting.GetValue(null);
            if (string.IsNullOrEmpty(key) || favourites() || searching() || mirrored() ||
                (bool)materialView.GetValue(null) || sort == null || groupBy.GetValue(sort).ToString() != "Auto")
            {
                Reset(null);
                return;
            }
            if (key != current) Reset(key);
            var buckets = new Dictionary<Category, List<object>>();
            foreach (var item in found)
            {
                var category = Resolve(item);
                if (!buckets.TryGetValue(category, out var list)) buckets.Add(category, list = new());
                list.Add(item);
            }
            if (buckets.Count == 0 || (buckets.Count == 1 && buckets.ContainsKey(Other)))
            {
                Reset(key);
                return;
            }

            var ordered = buckets.Keys.OrderBy(c => c.Rank).ToArray();
            if (selected != null && (ordered.Length < 2 || !ordered.Any(c => c.Id == selected))) Reset(key);
            var replacement = new List<object>(ordered.Length);
            int visible = 0;
            foreach (var category in ordered)
            {
                var cards = buckets[category];
                choices.Add(new Choice(category, category.Label + " (" + cards.Count + ")"));
                if (selected != null && selected != category.Id) continue;
                var section = newSection.Invoke(null, new object[] { category.Label, null });
                var destination = (IList)entries.GetValue(section);
                foreach (var card in cards) destination.Add(card);
                replacement.Add(section);
                visible += cards.Count;
            }
            // Keep the original result intact until every replacement is ready.
            foreach (var old in sections)
            {
                ((IList)entries.GetValue(old)).Clear();
                pool.Add(old);
            }
            sections.Clear();
            foreach (var section in replacement) sections.Add(section);
            shownCount.SetValue(null, visible);
        }

        internal void Select(string id)
        {
            if (id != null && !choices.Any(x => x.Category.Id == id)) return;
            selected = id;
            Dirty();
            scrollTop();
        }

        internal void Bar(ref Rect rect)
        {
            if (choices.Count < 2 || current != (string)view.GetValue(null) ||
                favourites() || searching()) return;
            if (rect.width < 210f || rect.height < 116f)
            {
                if (selected != null) Select(null);
                return;
            }
            const float height = 28f, gap = 3f, allWidth = 48f, arrow = 26f;
            float left = rect.x, y = rect.y, width = rect.width - allWidth - gap;
            int perPage = Math.Max(1, (int)(width / 145f));
            var pages = (choices.Count + perPage - 1) / perPage;
            page = Math.Min(page, pages - 1);
            bool Tab(Rect button, string caption, bool active)
            {
                if (!active) return Widgets.ButtonText(button, caption);
                Widgets.DrawHighlightSelected(button);
                Widgets.ButtonText(button, caption, drawBackground: false, active: false);
                return false;
            }
            if (Tab(new Rect(left, y, allWidth, height), "All", selected == null))
                ArchitectSections.Select(null);
            left += allWidth + gap;
            if (pages > 1)
            {
                if (Widgets.ButtonText(new Rect(left, y, arrow, height), "<")) page = (page + pages - 1) % pages;
                if (Widgets.ButtonText(new Rect(rect.xMax - arrow, y, arrow, height), ">")) page = (page + 1) % pages;
                left += arrow + gap;
                width -= 2 * (arrow + gap);
            }
            float step = (width + gap) / Math.Min(perPage, choices.Count);
            for (int i = 0; i < perPage && page * perPage + i < choices.Count; ++i)
            {
                var choice = choices[page * perPage + i];
                var button = new Rect(left + step * i, y, step - gap, height);
                string text = choice.Caption;
                if (Text.CalcSize(text).x > button.width - 12f)
                {
                    TooltipHandler.TipRegion(button, text);
                    text = text.Truncate(button.width - 12f);
                }
                if (Tab(button, text, selected == choice.Category.Id))
                    ArchitectSections.Select(choice.Category.Id);
            }
            rect.yMin += height + gap;
        }
    }
}
