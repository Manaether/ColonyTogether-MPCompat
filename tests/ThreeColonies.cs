using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

internal static partial class Behavior
{
    // Characterize the installed upstream code separately from our regression
    // assertions. A changed upstream result calls for a new review, not a patch.
    public static void ThreeColonies()
    {
        var travel = Load("3546716725/1.6/Assemblies/WalkTheWorld.dll").GetType("WalkTheWorld.WalkTheWorld", true);
        // Inspect IL only. The 1.6 mod settings depend on the older Unity runtime.
        var choose = PatchProcessor.GetOriginalInstructions(AccessTools.Method(travel, "ShowChoosingWindow"));
        var result = (FieldInfo)choose.Single(i => i.opcode == OpCodes.Stfld && i.operand is FieldInfo f &&
            f.FieldType == typeof(List<Pawn>)).operand;
        int init = choose.FindIndex(i => i.StoresField(result));
        int add = choose.FindIndex(i => i.operand is MethodInfo m && m.Name == "Add" && m.DeclaringType == typeof(WindowStack));
        int read = choose.FindLastIndex(i => i.LoadsField(result));
        var callbacks = choose.Where(i => i.opcode == OpCodes.Ldftn).Select(i => (MethodInfo)i.operand).ToArray();
        bool delayed = init > 0 && choose[init-1].opcode == OpCodes.Newobj &&
            choose[init-1].operand is ConstructorInfo ctor && ctor.DeclaringType == typeof(List<Pawn>) &&
            ctor.GetParameters().Length == 0 && init < add && add < read && callbacks.Length == 2 &&
            callbacks.All(cb => PatchProcessor.GetOriginalInstructions(cb).Any(i => i.StoresField(result)));
        Console.WriteLine(delayed ? "RISK #88 AlwaysAsk returns the initial empty list before the two UI callbacks replace it"
            : "REVIEW #88 upstream selection code changed");

        var fort = Load("3498575851/1.7/Assemblies/Fortified.dll");
        var component = fort.GetType("Fortified.GameComponent_Huntdown", true);
        var instance = fort.GetType("Fortified.HuntdownInstance", true);
        var hunt = Activator.CreateInstance(component, new object[] { null });
        var list = (IList)AccessTools.Property(component, "InstancesForReading").GetValue(hunt);
        var def = Dummy(fort.GetType("Fortified.HuntdownDef", true));
        var lookup = AccessTools.Method(component, "InstanceOf", new[] { def.GetType() });
        foreach (var owner in new[] { "A", "B" })
        {
            var item = Activator.CreateInstance(instance);
            AccessTools.Field(instance, "def").SetValue(item, def);
            AccessTools.Field(instance, "source").SetValue(item, owner);
            AccessTools.Field(instance, "boundPawn").SetValue(item, Dummy(typeof(Pawn)));
            AccessTools.Field(instance, "hasBoundPawn").SetValue(item, true);
            list.Add(item);
        }
        var first = lookup.Invoke(hunt, new[] { def });
        (list[0], list[1]) = (list[1], list[0]);
        var second = lookup.Invoke(hunt, new[] { def });
        Console.WriteLine(first == list[1] && second == list[0]
            ? "RISK #154/#164 Fortified resolves simultaneous same-def hunts by list order"
            : "REVIEW #154/#164 inspect new hunt resolution");

        var ct = Load("3825809806/Assemblies/ColonyTogether.Prototype.dll");
        WalkEdge(travel, ct);
        var warrants = ct.GetType("ColonyTogether.SimpleWarrantsCompatibility", true);
        var accept = AccessTools.Method(warrants, "AcceptOnHost", new[] { typeof(string) });
        Check(accept.IsStatic && accept.ReturnType == typeof(bool) &&
            new[] { "", new string('x', 257) }.All(id => accept.Invoke(null, new object[] { id }) is false),
            "#190 installed CT warrant handler refuses empty and oversized IDs before game access");

        var rest = Load("3515165298/1.6/Assemblies/AT1.6.dll").GetType("CaravanDontRest.CompNightRestControl", true);
        var setting = AccessTools.Property(rest, "AlmostThere");
        var toggle = AccessTools.GetDeclaredMethods(rest).Single(m => m.Name.Contains("<GetGizmos>") &&
            m.ReturnType == typeof(void) && m.GetParameters().Length == 0 &&
            PatchProcessor.GetOriginalInstructions(m).Any(i => i.Calls(setting.SetMethod)));
        var groupA = Activator.CreateInstance(rest);
        var groupB = Activator.CreateInstance(rest);
        foreach (var expected in new[] { 1, 2, 0 })
        {
            toggle.Invoke(groupA, null);
            Check((int)setting.GetValue(groupA) == expected && (int)setting.GetValue(groupB) == 0,
                $"#125 native rest toggle {expected} leaves second caravan unchanged locally");
        }
    }

    // Run the real 1.6 edge predicate without opening a window, creating a
    // caravan or asking the game to generate a destination. Only Find is stubbed.
    private static class EdgeFixture
    {
        internal static Map Map;
        internal static Selector Selection;
        public static bool GetMap(ref Map __result) { __result = Map; return false; }
        public static bool GetSelector(ref Selector __result) { __result = Selection; return false; }
    }

    private static void WalkEdge(Type travel, Assembly ct)
    {
        var gate = AccessTools.Method(ct.GetType("ColonyTogether.NativeSimulationGate", true), "AllowTick");
        bool Ticks(string role) => (bool)gate.Invoke(null, new object[] { role, true });
        Check(!Ticks("client") && Ticks("host"), "#88 CT native simulation ticks only on the ready host of the two seats");
        var logic = Dummy(travel);
        var detect = AccessTools.Method(travel, "GetLeavingPawn");
        var last = AccessTools.Field(travel, "lastEnterPos");
        last.SetValue(logic, IntVec3.Zero);
        var pawn = (Pawn)Dummy(typeof(Pawn));
        pawn.drafter = (Pawn_DraftController)Dummy(typeof(Pawn_DraftController));
        var drafted = AccessTools.Field(typeof(Pawn_DraftController), "draftedInt");
        var position = AccessTools.Field(typeof(Thing), "positionInt");
        EdgeFixture.Map = (Map)Dummy(typeof(Map));
        EdgeFixture.Map.info = new MapInfo { Size = new IntVec3(100, 1, 100) };
        EdgeFixture.Selection = (Selector)Dummy(typeof(Selector));
        var selection = new List<object>();
        AccessTools.Field(typeof(Selector), "selected").SetValue(EdgeFixture.Selection, selection);
        var h = new Harmony("isolated.threecolonies.edge");
        try
        {
            h.Patch(AccessTools.PropertyGetter(typeof(Find), "CurrentMap"), prefix: new HarmonyMethod(typeof(EdgeFixture), "GetMap"));
            h.Patch(AccessTools.PropertyGetter(typeof(Find), "Selector"), prefix: new HarmonyMethod(typeof(EdgeFixture), "GetSelector"));
            bool Detected(int x, int z)
            {
                position.SetValue(pawn, new IntVec3(x, 0, z));
                return ReferenceEquals(detect.Invoke(logic, null), pawn);
            }
            selection.Add(pawn);
            Check(!Detected(0, 40), "#88 undrafted pawn ignored even at the edge");
            drafted.SetValue(pawn.drafter, true);
            Check(!Detected(1, 40) && !Detected(98, 40), "#88 one cell short does not trigger");
            Check(Detected(0, 40) && Detected(99, 40) && Detected(40, 0) && Detected(40, 99),
                "#88 drafted selected pawn recognized on all four outer edges");
            selection.Clear();
            Check(!Detected(0, 40), "#88 host with no local selection misses the same pawn");
            selection.Add(pawn);
            last.SetValue(logic, new IntVec3(0, 0, 40));
            Check(!Detected(0, 40) && Detected(0, 41), "#88 same last entry cell ignored, adjacent edge accepted");
        }
        finally
        {
            h.UnpatchAll(h.Id);
            EdgeFixture.Map = null;
            EdgeFixture.Selection = null;
        }
    }
}
