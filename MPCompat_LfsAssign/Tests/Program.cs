using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;

string game = Environment.GetEnvironmentVariable("RW_GAME");
string workshop = Environment.GetEnvironmentVariable("RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx, n) => File.Exists(Path.Combine(game, n.Name + ".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game, n.Name + ".dll")) : null;

var harmony = new Harmony("assign.policy.performance.isolated");
foreach (var key in new[] { "Available", "InSession" })
    harmony.Patch(AccessTools.PropertyGetter(typeof(Multiplayer), key), prefix: new HarmonyMethod(typeof(Fixture), nameof(Fixture.SessionGetter)));
var ct = Assembly.LoadFrom(Path.Combine(workshop, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Type Ct(string name) => ct.GetType("ColonyTogether." + name, true);
var policyGameType = Ct("ColonyPolicyGame");
var rulesType = Ct("SettlementData");
var policyBookType = Ct("ColonyPolicyBook");
var policiesType = Ct("ColonyPolicies");
var bookField = AccessTools.Field(policyGameType, "Book");
var templatesField = AccessTools.Field(policyBookType, "Templates");
var settingsField = AccessTools.Field(rulesType, "Settings");
harmony.Patch(AccessTools.PropertyGetter(policyGameType, "Current"), prefix: new HarmonyMethod(typeof(Fixture), nameof(Fixture.PolicyGameGetter)));
harmony.Patch(AccessTools.PropertyGetter(policiesType, "Rules"), prefix: new HarmonyMethod(typeof(Fixture), nameof(Fixture.RulesGetter)));
var uiCore = Assembly.LoadFrom(Path.Combine(workshop, "3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
var ui = Assembly.LoadFrom(Path.Combine(workshop, "3852278467/Versions/1.7/Assemblies/UIRethemedAssign.dll"));
Type Ui(string name) => ui.GetType("UIRethemed.Assign." + name, true);
var mod = Assembly.LoadFrom(Environment.GetEnvironmentVariable("ASSIGN_COMPAT_DLL"));
var bridge = mod.GetType("MPCompat_LfsAssign.PolicyBridge", true);
var startup = mod.GetType("MPCompat_LfsAssign.Startup", true);
var visibility = AccessTools.Method(Ct("ColonyPolicyVisibility"), "Visible").CreateDelegate<Func<string, int, int, bool>>();
AccessTools.Method(bridge, "Init").Invoke(null, null);
AccessTools.Method(startup, "InstallLists").Invoke(null, new object[] { harmony, Ui("PolicyKind") });
foreach (var (type, method) in new[] { ("AssignTable", "PolicyChoices"), ("PolicyPanel", "TrayHeight"),
    ("PolicyPanel", "KindTray"), ("PolicyWindow", "List"), ("PolicyWindow", "First") })
{
    var original = AccessTools.DeclaredMethod(Ui(type), method);
    Check(PatchProcessor.GetCurrentInstructions(original).Count(i => i.Calls(AccessTools.Method(startup, "Display"))) == 1,
        type + "." + method + " uses filtered display reads");
}
Check(Harmony.GetPatchInfo(AccessTools.DeclaredMethod(Ui("PolicyWindow"), "Taken")) == null &&
      Harmony.GetPatchInfo(AccessTools.PropertyGetter(Ui("PolicyKind+FoodKind"), "Policies")) == null,
    "Uniqueness checks and underlying getter stay native");
int requests = 0;
int colony = 1;
Policy currentDefault = null;
AccessTools.Field(bridge, "actingGetter").SetValue(null, (Func<int>)(() => colony));
AccessTools.Field(bridge, "visibleFunc").SetValue(null, (Func<string, int, int, bool>)((kind, id, actor) =>
{
    requests++;
    return visibility(kind, id, actor);
}));
AccessTools.Field(bridge, "currentDefaultFunc").SetValue(null, (Func<string, Policy>)(_ => currentDefault));

(Fixture.PolicyGame, Fixture.Rules) = NewSession();
var settings = (Dictionary<string, int>)settingsField.GetValue(Fixture.Rules);
var links = (Dictionary<(int, string, int), int>)templatesField.GetValue(bookField.GetValue(Fixture.PolicyGame));
var kind = RuntimeHelpers.GetUninitializedObject(Ui("PolicyKind+FoodKind"));
var display = AccessTools.Method(startup, "Display").CreateDelegate<Func<IReadOnlyList<Policy>, object, IReadOnlyList<Policy>>>();
var source = Enumerable.Range(1, 1500).Select(PolicyWithId).ToList();
for (int id = 1; id <= 500; id++)
{
    foreach (var owner in new[] { 1, 2 })
    {
        int copy = id + owner * 500;
        links.Add((owner, "food", id), copy);
        settings["policy-food:0:" + copy] = owner;
    }
}
IReadOnlyList<Policy> Rows() => display(source, kind);
Fixture.InSession = true;
Check(Rows().Select(p => p.id).SequenceEqual(Enumerable.Range(501, 500)), "Opening sees only own copies");
int initialRequests = requests;
var before = GC.GetAllocatedBytesForCurrentThread();
var clock = Stopwatch.StartNew();
for (int draw = 0; draw < 600; draw++)
    Rows();
clock.Stop();
int repeated = requests - initialRequests;
Console.WriteLine($"600 display reads, 1,500 policies each: {clock.Elapsed.TotalMilliseconds:F2} ms, " +
    $"{GC.GetAllocatedBytesForCurrentThread() - before:N0} allocated bytes, {repeated:N0} full visibility calls");
Check(repeated == 0, "Unchanged draws reuse the filtered results without re-entering CT visibility");

var recreatedInput = new List<Policy>(source);
Check(ReferenceEquals(Rows(), display(recreatedInput, kind)),
    "An equivalent intermediate list from CT reuses the visible rows across frames");
colony = 2;
Check(Rows().Select(p => p.id).SequenceEqual(Enumerable.Range(1001, 500)), "Colony switch refreshes immediately");
colony = 1;
settings["policy-food:0:501"] = 2;
Check(Rows()[0].id == 1, "Owner overwrite at unchanged dictionary size restores the original");
settings["policy-food:0:501"] = 1;
currentDefault = source[0];
Check(Rows()[0].id == 1, "Changing the default keeps the original available");
currentDefault = source[1000];
Check(Rows()[0].id == 501, "A foreign default cannot bypass ownership");
currentDefault = null;
links[(1, "food", 1)] = 1001;
Check(Rows()[0].id == 1, "Template target overwrite at unchanged dictionary size updates the original");
links[(1, "food", 1)] = 501;
var replacement = PolicyWithId(7001);
source[500] = replacement;
Check(Rows()[0].id == 1 && Rows().Contains(replacement), "Same-size policy replacement uses current objects and IDs");
source[500] = PolicyWithId(501);
Check(ReferenceEquals(Rows()[0], source[500]), "Replacement with reused ID refreshes object references");
source.Reverse();
Check(ReferenceEquals(Rows()[0], source[500]), "Reordering the underlying list refreshes display order");
source.Reverse();
Fixture.InSession = false;
Check(ReferenceEquals(Rows(), source), "Disconnect uses unfiltered source");
(Fixture.PolicyGame, Fixture.Rules) = NewSession();
Fixture.InSession = true;
Check(Rows().Count == source.Count, "Reconnect with matching policy IDs has fresh visibility");
Check(source.Count == 1500, "Display reads preserve the underlying database");

(object, object) NewSession()
{
    var policyGame = RuntimeHelpers.GetUninitializedObject(policyGameType);
    bookField.SetValue(policyGame, Activator.CreateInstance(policyBookType));
    var rules = Activator.CreateInstance(rulesType);
    ((IList)AccessTools.Field(rulesType, "Sites").GetValue(rules)).Add(Activator.CreateInstance(Ct("SettlementRecord")));
    return (policyGame, rules);
}

static Policy PolicyWithId(int id)
{
    var policy = (Policy)RuntimeHelpers.GetUninitializedObject(typeof(FoodPolicy));
    policy.id = id;
    return policy;
}

static void Check(bool success, string name)
{
    if (!success) throw new InvalidOperationException(name);
    Console.WriteLine("OK " + name);
}

static class Fixture
{
    internal static bool InSession;
    internal static object Rules;
    internal static object PolicyGame;
    public static bool RulesGetter(ref object __result) { __result = Rules; return false; }
    public static bool PolicyGameGetter(ref object __result) { __result = PolicyGame; return false; }
    public static bool SessionGetter(MethodBase __originalMethod, ref bool __result)
    {
        __result = InSession && __originalMethod.Name == "get_InSession";
        return false;
    }
}
