using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_MultiplayerSaveOptimization;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx, n) => File.Exists(Path.Combine(game, n.Name + ".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game, n.Name + ".dll")) : null;
AssemblyLoadContext.Default.Resolving += (ctx, n) =>
{
    string dll = Path.Combine(ws, "2023507013/1.7/Assemblies", n.Name + ".dll");
    return File.Exists(dll) ? ctx.LoadFromAssemblyPath(dll) : null;
};
var core = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"));
var sandbox = new Harmony("isolated.saveoptimization.probe");
void Stub(MethodBase method, string handler) => sandbox.Patch(method, prefix: new HarmonyMethod(typeof(ProbeSession), handler));
foreach (var name in new[] { "Message", "Warning", "Error" })
    Stub(AccessTools.Method(typeof(Log), name, new[] { typeof(string) }), nameof(ProbeSession.Record));
Stub(AccessTools.PropertyGetter(typeof(GenFilePaths), "SaveDataFolderPath"), nameof(ProbeSession.Scratch));
Stub(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), nameof(ProbeSession.Off));
int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    count++;
}

Type Ct(string t) => core.GetType("ColonyTogether." + t, true);
var ranchType = Ct("RanchData");
var partition = Ct("RanchPartition");
var rows = (IList)ranchType.GetField("Partitions").GetValue(Activator.CreateInstance(ranchType));
var animal = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
animal.defName = "ProbeAnimal";
object Add(int map, int group, params AutoSlaughterConfig[] configs)
{
    var part = Activator.CreateInstance(partition);
    partition.GetField("MapId").SetValue(part, map);
    partition.GetField("Group").SetValue(part, group);
    partition.GetField("Configs").SetValue(part, configs.ToList());
    rows.Add(part);
    return part;
}
AutoSlaughterConfig Standard() => new() { animal = animal };
var active = Add(1, 1, Standard());
var cabin = Add(42, 3, Standard());
Add(0, 3, Standard());
Add(7, 2, Standard());
var custom = Add(8, 2, Standard(), new() { animal = animal, maxTotal = 0 });
RuntimeHelpers.RunClassConstructor(typeof(Startup).TypeHandle);
Check(Multiplayer.Available && Multiplayer.HostApiVersion == 12, "Multiplayer API available");
foreach (var target in new[]{AccessTools.Method(Ct("Bridge"), "StartHost"), AccessTools.Method(Ct("Authority"), "BeforeServerSave"),
    AccessTools.Method(typeof(Game), "DeinitAndRemoveMap"), AccessTools.Method(typeof(GameDataSaveLoader), "SaveGame", new[]{typeof(string)})})
    Check(Harmony.GetPatchInfo(target)?.Owners.Contains(Startup.Id) == true, target.Name + " hook registered");
int Compact(int[] ids, int next, int? removed = null) =>
    RanchStore.Compact(rows, ids, next, removed);
Check(Compact(new[]{1,42},43)==2 && rows.Count==3 && rows[0]==active && rows[1]==cabin && rows[2]==custom,
    "only old default records are removed, including map zero");
Check(Compact(new[]{1,42},43)==0,"a second cleanup is a no-op");
foreach (var config in new[] {
    new AutoSlaughterConfig { animal=animal, maxTotal=1 }, new() { animal=animal, maxMales=0 },
    new() { animal=animal, maxFemales=0 }, new() { animal=animal, maxMalesYoung=2 },
    new() { animal=animal, maxFemalesYoung=3 }, new() { animal=animal, allowSlaughterPregnant=true },
    new() { animal=animal, allowSlaughterBonded=true }, new() { animal=null }
}) Add(12, rows.Count, config);
Add(44, 1, Standard());
Add(-1, 1, Standard());
Add(4, 0, Standard());
Add(5, 1, new AutoSlaughterConfig[] { null });
Check(Compact(new[]{1,42},43)==0,"all five limits, both flags, unknown IDs and malformed rows survive");
Add(9, 3, Standard());
Add(10, 4, Standard());
Check(Compact(Array.Empty<int>(),43)==0 && Compact(new[]{1,42},42)==0 &&
      Compact(new[]{1,1},43)==0, "missing or inconsistent map snapshots cannot prune");
Check(Compact(new[]{1,42},43,9)==1 && Compact(new[]{1,42},43,9)==0 &&
      Compact(new[]{1,42},43)==1, "map disposal touches only the requested ID");
// Drive the registered host hooks with real CT records and a simulated map list.
var world = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
var component = (GameComponent)RuntimeHelpers.GetUninitializedObject(Ct("MultiplayerGameComponent"));
var ranch = Activator.CreateInstance(ranchType);
Ct("MultiplayerGameComponent").GetField("Ranch").SetValue(component, ranch);
ranchType.GetField("Partitions").SetValue(ranch, rows);
world.components = new() { component };
world.uniqueIDsManager = (UniqueIDsManager)RuntimeHelpers.GetUninitializedObject(typeof(UniqueIDsManager));
AccessTools.Field(typeof(UniqueIDsManager),"nextMapID").SetValue(world.uniqueIDsManager, 43);
Map Map(int id)
{
    var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
    map.uniqueID = id;
    return map;
}
AccessTools.Field(typeof(Game),"maps").SetValue(world, new List<Map> { Map(1), Map(42) });
var gameField = AccessTools.Field(typeof(Current),"gameInt");
var hostField = AccessTools.Field(Ct("Bridge"),"Host");
object authority = RuntimeHelpers.GetUninitializedObject(Ct("Authority"));
AccessTools.Field(Ct("Authority"),"component").SetValue(authority, component);
var oldGame = gameField.GetValue(null);
var oldHost = hostField.GetValue(null);
void Call(string name, params object[] a) => AccessTools.Method(typeof(Startup),name).Invoke(null,a);
try
{
    gameField.SetValue(null,world);
    int total = rows.Count;
    Add(9, 2, Standard());
    Call("BeforeSave",authority);
    Check(rows.Count==total+1,"a guest cannot trigger cleanup");
    Call("Starting",component);
    Check(rows.Count==total,"host startup cleans an existing world");
    hostField.SetValue(null,authority);
    Add(9, 2, Standard());
    Call("BeforeSave",authority);
    Check(rows.Count==total && rows[0]==active && rows[1]==cabin,"pre-save sweep preserves loaded maps");
    var disposed = Map(9);
    Add(9, 2, Standard());
    Call("Removed",world,disposed);
    Check(rows.Count==total+1,"an unfinished map removal is ignored");
    AccessTools.PropertySetter(typeof(Map),"Disposed").Invoke(disposed, new object[]{true});
    Call("Removed",world,disposed);
    Check(rows.Count==total,"finished map removal reclaims defaults");
    GridChecks.Run(Check);
    SaveChecks.Run(core, sandbox, Check);
}
finally
{
    hostField.SetValue(null,oldHost);
    gameField.SetValue(null,oldGame);
}
Stub(AccessTools.PropertyGetter(typeof(RaceProperties), "IsAnomalyEntity"), nameof(ProbeSession.Off));
ProbeSession.Partition = partition;
Stub(AccessTools.Method(typeof(GenTypes), "GetTypeInAnyAssembly"), nameof(ProbeSession.Resolve));
FleshTypeDefOf.Normal = new FleshTypeDef { isOrganic = true };
FleshTypeDefOf.Mechanoid = new FleshTypeDef();
try { RoundTrip.Run(core, args.FirstOrDefault(), Check); }
finally
{
    foreach (var name in new[] { "input.xml", "before.xml", "after.xml", "custom.xml", "roundtrip.xml" })
        File.Delete(Path.Combine(ProbeSession.Folder, name));
    if (!Directory.EnumerateFileSystemEntries(ProbeSession.Folder).Any()) Directory.Delete(ProbeSession.Folder);
}
Console.WriteLine($"{count} save optimization checks passed.");

internal static class ProbeSession
{
    internal static readonly List<string> Messages = new();
    internal static readonly string Folder = Directory.CreateTempSubdirectory("ranch-probe-").FullName;
    public static bool Scratch(ref string __result) { __result = Folder; return false; }
    public static bool Off(ref bool __result) { __result = false; return false; }
    internal static Type Partition;
    public static bool Resolve(string __0, ref Type __result)
    {
        if (__0 != Partition.FullName) return true;
        __result = Partition;
        return false;
    }
    public static bool Record(string __0)
    {
        if (__0.Contains("[MPCompat_MultiplayerSaveOptimization]")) Messages.Add(__0);
        if (__0.Contains("thread") || __0.Contains("DefOf") || __0.Contains("UnityData")) return false;
        Console.WriteLine(__0[..Math.Min(__0.Length, 200)]);
        return false;
    }
}
