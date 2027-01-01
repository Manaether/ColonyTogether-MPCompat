using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using MPCompat_MultiplayerSaveOptimization;
using UnityEngine;
using Verse;

internal static class GridChecks
{
    internal static void Run(Action<bool, string> check)
    {
        Color native = new(0.5f, 0.25f, 0.75f, 1f);
        var colors = new List<Color> { native, native };
        check(GravshipGrid.IsDefaultGrid(colors, 2, native), "an exact complete Gravship grid can be omitted");
        check(!GravshipGrid.IsDefaultGrid(colors, 3, native), "an undersized Gravship grid is left to the native serializer");
        check(!GravshipGrid.IsDefaultGrid(colors, 1, native), "an oversized Gravship grid is left to the native serializer");
        check(!GravshipGrid.IsDefaultGrid(null, 2, native), "a null Gravship grid is left to the native serializer");
        check(!GravshipGrid.IsDefaultGrid(new List<Color>(), 0, native), "a missing Gravship map size cannot authorize omission");
        colors[1] = new Color(MathF.BitIncrement(native.r), native.g, native.b, native.a);
        check(!GravshipGrid.IsDefaultGrid(colors, 2, native), "one custom color below save XML precision retains the Gravship grid");
        colors[1] = new Color(native.r, native.g, native.b, MathF.BitDecrement(native.a));
        check(!GravshipGrid.IsDefaultGrid(colors, 2, native), "one custom alpha retains the Gravship grid");
        Color nonFinite = new(float.PositiveInfinity, native.g, native.b, native.a);
        check(!GravshipGrid.IsDefaultGrid(new List<Color> { nonFinite }, 1, nonFinite), "an invalid native color cannot authorize omission");

        var harmony = new Harmony("isolated.saveoptimization.gravship");
        string path = Path.Combine(Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS"),
            "3609835606/1.7/Assemblies/VanillaGravshipExpanded.dll");
        if (!File.Exists(path))
        {
            GravshipGrid.Install(harmony);
            check(!harmony.GetPatchedMethods().Any(), "optional Gravship mod can be absent");
            return;
        }

        var assembly = Assembly.LoadFrom(path);
        var type = assembly.GetType("VanillaGravshipExpanded.MaintenanceAndDeterioration_MapComponent", throwOnError: true);
        var expose = AccessTools.DeclaredMethod(type, nameof(MapComponent.ExposeData));
        try
        {
            GravshipGrid.Install(harmony);
            check(harmony.GetPatchedMethods().SequenceEqual(new[] { expose }), "only Gravship ExposeData is patched");
            var patched = PatchProcessor.GetCurrentInstructions(expose);
            var expected = PatchProcessor.GetOriginalInstructions(expose);
            var index = expected.FindIndex(i => i.operand is MethodInfo m && m.DeclaringType == typeof(Scribe_Collections));
            check(index >= 0 && patched[index + 1].operand is MethodInfo m && m.DeclaringType == typeof(GravshipGrid),
                "only the Gravship color grid serialization call is wrapped");
            check(patched.Count == expected.Count + 1 && expected.Where((_, i) => i != index).Select(i => (i.opcode, i.operand))
                .SequenceEqual(patched.Where((_, i) => i != index && i != index + 1).Select(i => (i.opcode, i.operand))),
                "the remainder of Gravship ExposeData keeps its native instructions");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    internal static void RoundTrip(Harmony sandbox, Action<bool,string> check, string path,
        Func<MapComponent,bool,string> save)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name=="VanillaGravshipExpanded");
        if (assembly == null) return;
        var type = assembly.GetType("VanillaGravshipExpanded.MaintenanceAndDeterioration_MapComponent", true);
        var field = type.GetField("vacBarrierColorGrid");
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        AccessTools.Field(typeof(Map), "cellIndices").SetValue(map, new CellIndices(2, 1));
        MapComponent Create() => (MapComponent)Activator.CreateInstance(type, map);
        GravshipGrid.Install(sandbox);
        var part = Create();
        var grid = (List<Color>)field.GetValue(part);
        XElement Grid(bool dedicated) => XElement.Parse(save(part,dedicated)).Element("game").Element(field.Name);
        check(Grid(false)?.Elements("li").Count()==2, "ordinary saves retain the default grid");
        check(Grid(true)==null && ReferenceEquals(grid,field.GetValue(part)), "sliced capture skips native defaults without mutating the grid");
        var restored = Create();
        Scribe.loader.InitLoading(path);
        Scribe.EnterNode("game");
        restored.ExposeData();
        Scribe.ExitNode();
        Scribe.loader.FinalizeLoading();
        check(((List<Color>)field.GetValue(restored)).SequenceEqual(grid), "native Gravship loader recreates omitted colors");
        grid[1] = new Color(.3f, .4f, .5f, .6f);
        check(Grid(true)?.Elements("li").Count()==2, "customized grid stored in full during sliced capture");
    }
}
