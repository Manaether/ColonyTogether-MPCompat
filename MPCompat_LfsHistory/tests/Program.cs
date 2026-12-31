using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_LfsHistory;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
var gameDir = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    foreach (string dir in new[] { gameDir, Path.Combine(ws, "3832843406/Versions/1.7/Assemblies"),
        Path.Combine(ws, "3825809806/Assemblies"), Path.Combine(ws, "3825809806/Compat/Api/Assemblies") })
    {
        string file = Path.Combine(dir, name.Name + ".dll");
        if (File.Exists(file)) return context.LoadFromAssemblyPath(file);
    }
    return null;
};

void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
}
var lfs = Assembly.LoadFrom(Path.Combine(ws, "3830774158/Versions/1.7/Assemblies/UIRethemedHistory.dll"));
var ct = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Type Lfs(string name) => lfs.GetType("UIRethemed.History." + name, true);
Type Ct(string name) => ct.GetType("ColonyTogether." + name, true);
var page = Lfs("GraphPage");
var chart = Lfs("GraphChart");
var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
Current.Game = game;
game.components = new();
var history = (History)RuntimeHelpers.GetUninitializedObject(typeof(History));
game.history = history;
var store = new LfsHistoryColonyData(game);
game.components.Add(store);
var native = new HistoryAutoRecorderGroup { def = new HistoryAutoRecorderGroupDef { defName = "Wealth" } };
var guest = new HistoryAutoRecorderGroup { def = native.def };
AccessTools.Field(typeof(History), "autoRecorderGroups").SetValue(history, new List<HistoryAutoRecorderGroup> { native });
var data = (GameComponent)Activator.CreateInstance(Ct("ColonyHistoryGraphGame"), game);
game.components.Add(data);
var guestSet = Activator.CreateInstance(Ct("ColonyGraphSet"));
var keyed = (IDictionary)AccessTools.Field(data.GetType(), "Colonies").GetValue(data);
keyed.Add(0, guestSet);
var guestList = (List<HistoryAutoRecorderGroup>)AccessTools.Field(guestSet.GetType(), "Groups").GetValue(guestSet);
guestList.Add(guest);
var harmony = new Harmony("probe.lfs.history");
AccessTools.Field(typeof(Multiplayer), "api").SetValue(null, typeof(Session));
var graphPatch = typeof(LfsHistoryColonyData).Assembly.GetType("MPCompat_LfsHistory.GraphViews", true);
AccessTools.Method(graphPatch, "Install").Invoke(null, new object[] { harmony, page });
AccessTools.Field(graphPatch, "readSeat").SetValue(null, (Func<Faction>)(() => Session.Seat));
List<HistoryAutoRecorderGroup> Groups() =>
    (List<HistoryAutoRecorderGroup>)AccessTools.Method(page, "AllGroups").Invoke(null, null);
var current = AccessTools.Field(page, "group");
Session.Seat = new Faction { loadID = 0 };
Check(Groups().Single() == guest, "dedicated host without native owner selects guest zero, never shared history");
AccessTools.Field(graphPatch, "readHost").SetValue(null, (Func<Faction>)(() => Session.Seat));
Session.Seat = new Faction { loadID = 8 };
Check(Groups().Count == 0, "missing seat on dedicated server cannot inherit unowned native data");
keyed.Clear();
Check(Groups().Single() == native, "single shared host retains native history before separate recording starts");
keyed.Add(0, guestSet);
AccessTools.Field(data.GetType(), "NativeOwner").SetValue(data, 7);
current.SetValue(null, guest);
var marks = AccessTools.Field(chart, "marksFor");
marks.SetValue(null, 12);
Session.Seat = new Faction { loadID = 7 };
Check(Groups().Single() == native && current.GetValue(null) == native, "open page changes to native colony");
Check((int)marks.GetValue(null) == -1, "equal-count event cache invalidated");
Session.Seat = new Faction { loadID = 8 };
Check(Groups().Count == 0 && current.GetValue(null) == null, "unreplicated seat clears stale chart");
Session.Seat = null;
Check(Groups().Count == 0, "spectator without a colony gets no host chart");
Session.Seat = new Faction { loadID = 0 };
Check(Groups().Single() == guest && history.Groups().Single() == native, "graph view never mutates simulation groups");
var refreshed = new HistoryAutoRecorderGroup { def = native.def };
guestList[0] = refreshed;
Check(Groups().Single() == refreshed && current.GetValue(null) == refreshed, "same-seat replication rebinds chart");
var allOwn = AccessTools.PropertyGetter(Lfs("OwnGraph"), "All");
GameComponent[] Own() => ((IEnumerable)allOwn.Invoke(null, null)).Cast<GameComponent>().ToArray();
var legacy = (GameComponent)Activator.CreateInstance(Lfs("RelationsRecord"), game);
game.components.Add(legacy);
Check(Own().Length == 0, "legacy global records are not relabeled as guest history");
object GetOrCreate(int id) => AccessTools.Method(store.GetType(), "GraphsFor").Invoke(store, new object[] { id, true });
GetOrCreate(0);
var first = Own();
Check(first.Length == 2 && first.All(g => g != legacy), "guest gets private ideology and relations series");
Session.Seat = new Faction { loadID = 7 };
GetOrCreate(7);
var second = Own();
Check(second.Length == 2 && !second.Intersect(first).Any(), "second colony has distinct record instances");
Session.Seat = new Faction { loadID = 0 };
Check(Own().SequenceEqual(first), "switching back restores original colony records");
Session.Seat = null;
Check(Own().Length == 0, "no unowned LFS lines or detail records for spectator");
var firstLine = Activator.CreateInstance(Lfs("RelationLine"));
var relations = first.Single(r => r.GetType() == Lfs("RelationsRecord"));
var lines = AccessTools.Field(relations.GetType(), "lines");
((IList)lines.GetValue(relations)).Add(firstLine);
var total = AccessTools.Field(firstLine.GetType(), "total");
total.SetValue(firstLine, new List<float> { float.NaN, 32, -40 });
var save = Path.Combine(AppContext.BaseDirectory, "graph-" + Guid.NewGuid().ToString("N") + ".xml");
try
{
    var row = (IExposable)GetOrCreate(0);
    Scribe.saver.InitSaving(save, "root");
    Scribe_Deep.Look(ref row, "sample");
    Scribe.saver.FinalizeSaving();
    harmony.Patch(AccessTools.Method(typeof(GenTypes), "GetTypeInAnyAssembly"), prefix: new HarmonyMethod(typeof(Session), nameof(Session.Resolve)));
    row = null;
    harmony.Patch(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), prefix: new HarmonyMethod(typeof(Session), nameof(Session.Skip)));
    Scribe.loader.InitLoading(save);
    Scribe_Deep.Look(ref row, "sample");
    Scribe.loader.FinalizeLoading();

    Check(row != null && (int)AccessTools.Field(row.GetType(), "owner").GetValue(row) == 0,
        "roundtrip keeps faction zero");
    var record = AccessTools.Field(row.GetType(), "relations").GetValue(row);
    var restored = (IList)lines.GetValue(record);
    Check(restored.Count == 1 && ((List<float>)total.GetValue(restored[0])).SequenceEqual(new float[] { float.NaN, 32, -40 }),
        "roundtrip retains real LFS daily lines and pre-install gaps");
}
finally { File.Delete(save); }
var ownFaction = new Faction { loadID = 0, def = new FactionDef { isPlayer = true } };
var foreign = new Faction { loadID = 7, def = new FactionDef { isPlayer = true } };
Pawn Person(Faction faction, GuestStatus status, Faction host = null)
{
    var p = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
    AccessTools.Field(typeof(Thing), "factionInt").SetValue(p, faction);
    p.guest = (Pawn_GuestTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_GuestTracker));
    p.guest.guestStatusInt = status;
    AccessTools.Field(typeof(Pawn_GuestTracker), "hostFactionInt").SetValue(p.guest, host);
    return p;
}
var slave = Person(ownFaction, GuestStatus.Slave);
var prisoner = Person(foreign, GuestStatus.Prisoner, ownFaction);
var citizen = Person(ownFaction, GuestStatus.Guest);
Session.People = new() { citizen, slave, prisoner,
    Person(ownFaction, GuestStatus.Prisoner, foreign), Person(foreign, GuestStatus.Guest) };
harmony.Patch(AccessTools.PropertyGetter(typeof(PawnsFinder), nameof(PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive)),
    prefix: new HarmonyMethod(typeof(Session), nameof(Session.AllPawns)));
var sampling = AccessTools.Field(GetOrCreate(0).GetType(), "sampling");
sampling.SetValue(null, ownFaction);
var sample = (List<Pawn>)AccessTools.Method(GetOrCreate(0).GetType(), "Population").Invoke(null, null);
sampling.SetValue(null, null);
Check(sample.SequenceEqual(new[] { citizen, slave, prisoner }, ReferenceEqualityComparer.Instance),
    "ideology counts residents and slaves by faction, prisoners by captor");
Session.Factions = (FactionManager)RuntimeHelpers.GetUninitializedObject(typeof(FactionManager));
game.tickManager = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
Session.Players = new() { ownFaction, foreign };
void Stub(MethodBase method, string prefix) => harmony.Patch(method, prefix: new HarmonyMethod(typeof(Session), prefix));
Stub(AccessTools.PropertyGetter(typeof(Find), "FactionManager"), nameof(Session.GetFactions));
Stub(AccessTools.PropertyGetter(typeof(FactionManager), "AllFactionsListForReading"), nameof(Session.GetPlayers));
Stub(AccessTools.PropertyGetter(typeof(Faction), "OfPlayerSilentFail"), nameof(Session.GetCurrent));
Stub(AccessTools.PropertyGetter(typeof(FactionManager), "OfPlayer"), nameof(Session.GetCurrent));
foreach (var type in new[] { "IdeoligionRecord", "RelationsRecord" })
    Stub(AccessTools.Method(Lfs(type), "CountInto"), nameof(Session.ObserveSample));
Session.Hosting = true;
store.GameComponentTick();
Check(Session.Samples.Count == 4 && first.All(g => Session.Samples[g] == 0) && second.All(g => Session.Samples[g] == 7),
    "host samples both LFS records once under each matching colony scope");
Check(Session.Acting == null && Session.Sent == store, "host restores scope before publishing the game component");
Session.Hosting = false;
Session.Samples.Clear();
store.GameComponentTick();
Check(Session.Samples.Count == 0, "guest does not replace replicated data with local samples");
Session.Active = false;
Check(Groups().Single() == native, "single-player uses original LFS history");

Check(Own().Single() == legacy, "legacy single-player own graph still available");

static class Session
{
    internal static Faction Seat;
    internal static bool Active = true;
    // The game has not built its mod registry in this headless process.
    public static bool Resolve(string __0, ref Type __result)
    {
        __result = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(__0)).FirstOrDefault(t => t != null);
        return __result == null;
    }
    internal static List<Pawn> People;
    public static bool AllPawns(ref List<Pawn> __result) { __result = People; return false; }
    public const int Version = 11;
    internal static bool Hosting;
    internal static FactionManager Factions;
    internal static List<Faction> Players;
    internal static Faction Acting;
    internal static object Sent;
    internal static Dictionary<GameComponent, int> Samples = new();
    public static bool GetFactions(ref FactionManager __result) { __result = Factions; return false; }
    public static bool GetPlayers(ref List<Faction> __result) { __result = Players; return false; }
    public static bool GetCurrent(ref Faction __result) { __result = Acting; return false; }
    public static bool IsHost() => Hosting;
    public static bool SendNow(object value) { if (Acting == null) Sent = value; return true; }
    public static IDisposable ColonyScope(object faction) { Acting = (Faction)faction; return new Scope(); }
    sealed class Scope : IDisposable { public void Dispose() => Acting = null; }
    public static bool ObserveSample(GameComponent __instance)
    {
        Samples.Add(__instance, Acting.loadID);
        return false;
    }
    public static bool Skip() => false;
    public static bool InSession() => Active;
}
