using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx, n) => File.Exists(Path.Combine(game, n.Name + ".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game, n.Name + ".dll")) : null;
var core = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"));
int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    count++;
}

var sandbox = new Harmony("isolated.colonycleanup.probe");
void Stub(MethodBase method, string handler) => sandbox.Patch(method, prefix: new HarmonyMethod(typeof(ProbeSession), handler));
if (!args.Contains("--startup"))
    foreach (var prop in new[] { "Available", "InSession", "IsHost" })
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer), prop), nameof(ProbeSession.Enabled));
foreach (var name in new[] { "Message", "Warning", "Error" })
    Stub(AccessTools.Method(typeof(Log), name, new[] { typeof(string) }), nameof(ProbeSession.Record));

if (args.Contains("--startup"))
{
    Stub(AccessTools.PropertyGetter(typeof(GenFilePaths), "SaveDataFolderPath"), nameof(ProbeSession.Scratch));
    var startup = typeof(MPCompat_ColonyCleanup.Startup);
    var watch = core.GetType("ColonyTogether.GenericModWatch", true);
    var pack = (ModContentPack)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
    foreach (var name in new[] { "packageIdInt", "packageIdPlayerFacingInt" })
        AccessTools.Field(typeof(ModContentPack), name).SetValue(pack, "mpcompat.colonycleanup");
    var packs = (System.Collections.IDictionary)AccessTools.Field(watch, "packOf").GetValue(null);
    packs[startup.Assembly] = pack;
    Check(Multiplayer.Available && Multiplayer.HostApiVersion == 12, "supplied facade detects CT API 12");
    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(startup.TypeHandle);
    Check(Harmony.HasAnyPatches("mpcompat.colonycleanup.diplomacy"), "diplomacy patches installed at startup");
    Check(Harmony.HasAnyPatches("mpcompat.colonycleanup.markers"), "CT accepts local click, dialog and removal action");
}
else if (args.Contains("--diplomacy"))
{
    Assembly.LoadFrom(Path.Combine(ws, "3832850311/Versions/1.7/Assemblies/UIRethemedFactions.dll"));
    DiplomacyChecks.Run(core, Check);
}
else if (args.Contains("--admin")) AdminChecks.Run(core, Check);
else if (args.Contains("--commands")) CommandChecks.Run(core, Check);
else MarkerChecks.Run(core, Check);
Console.WriteLine($"{count} isolated Colony Cleanup checks passed.");

internal static class ProbeSession
{
    private static string scratch;
    public static bool Scratch(ref string __result) { __result = scratch ??= Directory.CreateTempSubdirectory("colony-cleanup-probe-").FullName; return false; }
    internal static bool Active = true;
    public static bool Enabled(ref bool __result) { __result = Active; return false; }
    public static bool Record(string __0) { Console.WriteLine(__0); return false; }
}
