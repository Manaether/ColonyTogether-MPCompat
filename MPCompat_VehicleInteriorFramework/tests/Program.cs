using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimworldMultiplayer.Api;
using MPCompat_VehicleInteriorFramework;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
var repo = Environment.GetEnvironmentVariable("RW_COMPAT") ?? Path.GetFullPath("../../../../..", AppContext.BaseDirectory);
var vehicles = Path.Combine(ws, "3014915404/1.7/Assemblies");
var vif = Path.Combine(ws, "3184281714/1.6 Vehicle Framework Integration/Assemblies");
var gap = Path.Combine(ws, "3071298014/1.7/Assemblies");
var dirs = new[] { game, vehicles, vif, Path.Combine(ws, "3854181992/1.7/Assemblies"), Path.Combine(ws, "3825809806/Assemblies") };
AssemblyLoadContext.Default.Resolving += (ctx, n) =>
{
    foreach (var dir in dirs)
    {
        string path = Path.Combine(dir, n.Name + ".dll");
        if (File.Exists(path)) return ctx.LoadFromAssemblyPath(path);
    }
    return null;
};
var core = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"));
Assembly.LoadFrom(Path.Combine(vehicles, "Vehicles.dll"));
Assembly.LoadFrom(Path.Combine(vif, "VehicleInteriorFramework.dll"));
if (args.Contains("--lfs"))
    Assembly.LoadFrom(Path.Combine(ws, "3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
if (args.Contains("--stack-gap"))
{
    if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "0MultiplayerAPI"))
        Assembly.LoadFrom(Path.Combine(gap, "0MultiplayerAPI.dll"));
    Assembly.LoadFrom(Path.Combine(gap, "StackGap.dll"));
}
if (!args.Contains("--standalone"))
{
    Assembly.LoadFrom(Path.Combine(repo, "MPCompat_WalkTheWorld/Assemblies/MPCompat_WalkTheWorld.dll"));
    Assembly.LoadFrom(Path.Combine(repo, "MPCompat_CaravanPlanning/Assemblies/Aetherion.CaravanPlanning.dll"));
}

int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    count++;
}

var sandbox = new Harmony("isolated.interior.probe");
void Stub(MethodBase method, string handler) => sandbox.Patch(method, prefix: new HarmonyMethod(typeof(ProbeSession), handler));
foreach (var name in new[] { "Message", "Warning", "Error" })
    Stub(AccessTools.Method(typeof(Log), name, new[] { typeof(string) }), nameof(ProbeSession.Record));
Stub(AccessTools.PropertyGetter(typeof(GenFilePaths), "SaveDataFolderPath"), nameof(ProbeSession.Scratch));
Stub(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), nameof(ProbeSession.Off));
if (args.Contains("--startup"))
{
    var startup = typeof(Startup);
    var watch = core.GetType("ColonyTogether.GenericModWatch", true);
    var pack = (ModContentPack)RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
    foreach (var name in new[] { "packageIdInt", "packageIdPlayerFacingInt" })
        AccessTools.Field(typeof(ModContentPack), name).SetValue(pack, Startup.Id);
    var packs = (System.Collections.IDictionary)AccessTools.Field(watch, "packOf").GetValue(null);
    packs[startup.Assembly] = pack;
    Check(Multiplayer.Available && Multiplayer.HostApiVersion == 12, "supplied facade detects CT API 12");
    // Install the switch before Harmony compiles the VIF readiness wrappers.
    sandbox.Patch(AccessTools.PropertyGetter(typeof(Bridge), "Host"),
        prefix: new HarmonyMethod(typeof(DepartureChecks), nameof(DepartureChecks.Host)));
    CargoBoxChecks.Setup();
    RuntimeHelpers.RunClassConstructor(startup.TypeHandle);
    Check(Startup.Ready && Harmony.HasAnyPatches(Startup.Id), "CT accepts actions and Harmony hooks");
    var formation = new CaravanBridge.Bindings();
    var helper = formation.SendHelper;
    var before = PatchProcessor.GetOriginalInstructions(helper);
    var after = PatchProcessor.GetCurrentInstructions(helper);
    var notices = AccessTools.DeclaredMethod(typeof(Messages), nameof(Messages.Message),
        new[] { typeof(string), typeof(LookTargets), typeof(MessageTypeDef), typeof(bool) });
    Check(Harmony.GetPatchInfo(helper)?.Transpilers.Count(p => p.owner == Startup.Id) == 1 &&
        before.Count(i => i.Calls(notices)) == 3 && after.Count(i => i.Calls(notices)) == 2 &&
        after.Count(i => i.Calls(formation.Form)) == 1 && after.Count(i =>
            i.Calls(AccessTools.Method(typeof(CaravanBridge), "NotifyStarted"))) == 1,
        "only the formation success notice is routed through the guest check");
    foreach (var target in new[]{formation.Send, formation.Check})
        Check(Harmony.GetPatchInfo(target)?.Prefixes.Any(p => p.owner == Startup.Id) == true,
            "guest caravan validation installed on " + target.Name);
    Check(Retrofit.Create(1, 2, 3, 7, 5) == 0, "offline retrofit refused");
    Check(Retrofit.Upgrade(1, 2, 3, 4, new[] { 5, 6, 7 }) == 0 && Retrofit.Upgrade(1, 2, 3, 4, null) == 0,
        "offline or missing upgrade preview refused");
    Check(Retrofit.Equip(1, 2, 3, 4) == 0 && !CargoBox.Transfer(1, 2, 3, 4, true), "offline retrofit and box access refused");
    Check(CargoBox.CollectFloor(1, 2) == -1, "floor collection refuses offline requests");
    Check(!CargoPlacement.PositionCargoBox(1, 2, 3, 0, -1, -1, 2, 2) &&
        !CargoPlacement.PositionCargoBox(1, 2, 3, 4, 2, 2, 3, 3), "offline cargo placement and movement refused");
    Check(Harmony.GetPatchInfo(CargoPlacement.Gizmos)?.Owners.Contains(Startup.Id) == true,
        "cab access supports placing and moving the cargo box");
    foreach (var method in new[] {
        AccessTools.DeclaredMethod(Bridge.Vif("RVwithPD.RemoteBox.EnterRemoteSeat_FloatMenuProvider"), "GetSingleOptionFor"),
        AccessTools.DeclaredMethod(Bridge.Vif("RVwithPD.RemoteBox.JobDriver_BoardViaCab"), "MakeNewToils"),
        AccessTools.DeclaredMethod(Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building"), "BoardPawn") })
        Check(method != null && Harmony.GetPatchInfo(method)?.Owners.Contains(Startup.Id) != true,
            "native Enter cab path retained for " + method?.Name);
    foreach (var target in CargoRoutes.Targets())
        Check(Harmony.GetPatchInfo(target)?.Owners.Contains(Startup.Id) == true, target.Name + " payload check installed");
    CargoBoxChecks.Integration(sandbox, Check);
    SeatChecks.Run(sandbox, Check);
    DepartureChecks.Run(sandbox, Check);
    UnloadChecks.Run(sandbox, Check);
    Check(CaravanBridge.Apply(null, null, null, null) < 0, "offline caravan request refused");
    AccessChecks.Run(sandbox, Check);
    AccessChecks.Selector(sandbox, args.Contains("--lfs"), Check);
    if (args.Contains("--stack-gap")) StackGapChecks.Run(sandbox, Check);
    ForceCommandChecks.Run(sandbox, Check);
    PowerChecks.Run(sandbox, Check);
    KeepCargoChecks.Run(Check);
}
else
{
    LayoutChecks.Run(ws, Check);
    UpgradeChecks.Run(Check);
    PayloadChecks.Run(Check);
    CargoBoxChecks.Run(Check);
    RetrofitChecks.Run(Check);
    OwnershipChecks.Run(Check);
    CaravanChecks.Run(Check);
    TravelChecks.Run(Check);
}
Console.WriteLine($"{count} isolated checks passed.");

internal static class ProbeSession
{
    private static string scratch;
    public static bool Scratch(ref string __result) { __result = scratch ??= Directory.CreateTempSubdirectory("vehicle-interior-probe-").FullName; return false; }
    public static bool Record(string __0) { Console.WriteLine(__0); return false; }
    public static bool Off(ref bool __result) { __result = false; return false; }
}
