using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME to the RimWorld directory.");
var workshop = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS to the RimWorld Workshop content directory.");
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    string dll = Path.Combine(game, name.Name + ".dll");
    if (File.Exists(dll)) return context.LoadFromAssemblyPath(dll);
    return name.Name.StartsWith("UnityEngine.", StringComparison.Ordinal) ? UnityFacade(context, name) : null;
};

int passed = 0;
void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException(description);
    Console.WriteLine("OK " + description);
    passed++;
}

const string expectedMana = "ca784967-abe1-4e9d-83fb-dab8aff53e28";
var mana = Assembly.LoadFrom(Path.Combine(workshop, "3846855664", "Assemblies", "AManaOdyssey.dll"));
Check(mana.ManifestModule.ModuleVersionId == Guid.Parse(expectedMana), "exercise the Mana Odyssey assembly that lost its bundled relay");

var harmony = new Harmony("isolated.manaodyssey.cast.probe");
void Stub(MethodBase method, string prefix) =>
    harmony.Patch(method, prefix: new HarmonyMethod(typeof(Stubs), prefix));

Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.Available)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.HostApiVersion)), nameof(Stubs.Version));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.Supports), new[] { typeof(string) }), nameof(Stubs.Yes));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RegisterAction),
    new[] { typeof(Type), typeof(string), typeof(int), typeof(ActionPolicy) }), nameof(Stubs.Register));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Message), new[] { typeof(string) }), nameof(Stubs.Log));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Warning), new[] { typeof(string) }), nameof(Stubs.Log));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }), nameof(Stubs.Log));

foreach (string player in new[] { "LocalPlayer", "CurrentPlayer" })
    Stub(AccessTools.PropertyGetter(typeof(Multiplayer), player), nameof(Stubs.Player));
var ct = Assembly.LoadFrom(Path.Combine(workshop, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
var official = Assembly.LoadFrom(Path.Combine(workshop,
    "3825809806/Compat/ManaOdysseyMultiplayer/Assemblies/ManaOdysseyMultiplayer.dll"));
var native64 = ct.ManifestModule.ModuleVersionId == new Guid("756c567e-e714-4b13-820a-276642c1c53f");
Stubs.HostVersion = native64 ? 12 : 11;
var orders = official.GetType("ManaOdysseyMultiplayer.SpellOrders", true);
Stub(AccessTools.PropertyGetter(typeof(LoadedModManager), "RunningModsListForReading"), nameof(Stubs.Mods));
foreach (var name in new[] { "RegisterLocalField", "RegisterHostField", "RegisterLocalComponent" })
    Stub(AccessTools.Method(typeof(Multiplayer), name), nameof(Stubs.Installed));
Stub(AccessTools.Method(typeof(Multiplayer), "RegisterPlayerHandler"), nameof(Stubs.Handler));

Check(!NativeSpells.Install(typeof(Pawn).Assembly), "skip unknown Mana builds");
NativeCastChecks.Prepare();
VisualChecks.Prepare(mana);
ModuleChecks.Load(args, ct, mana, Check);
if (native64)
{
    Stubs.RefuseCast = args.Contains("--refuse-native");
    Native64.Prepare(mana, official, workshop, harmony);
    Check(!NativeSpells.Install(mana), "0.64 handles casts without a second relay");
    Check(!new Harmony("mpcompat.manaodyssey.ownclocks.native").GetPatchedMethods().Any(),
        "no local rewiring of official 0.64 handlers");
}
if (!native64 && args.Contains("--refuse-visuals"))
{
    Stubs.RefuseVisuals = true;
    bool refused = false;
    try { NativeSpells.Install(mana); }
    catch (InvalidOperationException ex) when (ex.Message == "Missing native visual hooks.") { refused = true; }
    Check(refused, "visual registration failure is visible");
    Check(!new Harmony("mpcompat.manaodyssey.ownclocks.native").GetPatchedMethods().Any(),
        "native integration rolls back its hooks on failed registration");
    Check(!NativeSpells.Install(mana), "no repeated registration after partial startup");
    return;
}
Stubs.RefuseSummons = !native64 && args.Contains("--refuse-summons");
if (!native64) Check(NativeSpells.Install(mana), "install native spell and visual handlers");
Check(!NativeSpells.Install(mana), "never double-register");
Check(!ReviewedBuilds.Matches(ReviewedBuilds.Core63, ReviewedBuilds.Orders64) &&
    !ReviewedBuilds.Matches(ReviewedBuilds.Core64, ReviewedBuilds.Orders63) &&
    !ReviewedBuilds.Matches(Guid.Empty, ReviewedBuilds.Orders64), "reject mixed and unknown builds");
AlliedCare.Install(mana);
AlliedCare.Install(mana);
if (Stubs.RefuseCast)
{
    Check(!Stubs.Actions.Contains("CastSpell:3"), "native cast registration refused");
    Check(!new Harmony("mpcompat.manaodyssey.ownclocks.care").GetPatchedMethods().Any(),
        "no allied exception after a refused native cast registration");
    return;
}
Check(Stubs.Actions.Count(a => a == "CastSpell:3") == 1, "one native v3 cast action");
if (args.Contains("--smart"))
{
    // Supply the two DefOf values SmartAutoCast binds at startup in a real game.
    RimWorld.JobDefOf.AttackMelee ??= new JobDef { defName = "AttackMelee" };
    RimWorld.StatDefOf.PainShockThreshold ??= new RimWorld.StatDef { defName = "PainShockThreshold" };
}
// The no-LFS run exercises the actual startup constructor, including when
// SmartAutoCast is loaded but has not yet run its startup constructor.
if (args.Contains("--smart") && !args.Contains("--clusters"))
{
    Assembly.LoadFrom(Path.Combine(workshop, "3856532344/1.7/Assemblies/MOSmartAutocast.dll"));
    Stubs.RefuseSmart = args.Contains("--refuse-smart");
    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Startup).TypeHandle);
    var active = new Harmony("mpcompat.manaodyssey.smartautocast").GetPatchedMethods().ToArray();
    if (Stubs.RefuseSmart)
        Check(active.Length == 0 && Stubs.SmartAttempted, "a refused Smart action rolls back Smart hooks only");
    else
        Check(Stubs.Actions.Count(s => s == "SpellModes:1") == 1 && active.Any(m => m.Name == "GizmoOnGUI")
            && active.Any(m => m.Name == "Think"), "SmartAutoCast startup with no LFS registers modes and AI hooks once");
    Check(AccessTools.TypeByName("UIRethemed.Gizmos.GizmoDraw") == null, "SmartAutoCast does not require LFS Gizmos");
}
ModuleChecks.StartClocks(mana, Check);
var summonHooks = new Harmony(native64 ? "rimworldmultiplayer.manaodyssey" : "mpcompat.manaodyssey.ownclocks.native.summons").GetPatchedMethods();
if (Stubs.RefuseSummons)
{
    Check(!summonHooks.Any(), "refused summon registration rolls back only summon hooks");
    NativeCastChecks.Run(mana, official, Check);
    return;
}
Check(Stubs.Actions.Count(s => s == "Cast:2") == 1 && Stubs.Actions.Count(s => s == "SetAuto:1") == 1,
    "one native summon cast and one auto-cast action");
Check(summonHooks.Any(m => m.Name == "CastAt") && summonHooks.Any(m => m.Name == "GizmoOnGUI"),
    "native summon manual orders and auto-cast hooks installed");
Check(AccessTools.Method(orders, "DrawsSameVisuals").Invoke(null, new object[] { mana }) is bool supported && supported == native64,
    "no change to the shared Council build list");
foreach (string channel in new[] { "transient-v1", "held-effects", "aura-v1" })
    Check(Stubs.Handlers.ContainsKey("mana-odyssey." + channel), "registered native " + channel);
var order = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.ManaAim", true), "Order");
Check(Harmony.GetPatchInfo(order).Prefixes.Count(p => p.PatchMethod.DeclaringType == orders) == 1,
    "only one native order prefix");
var input = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.Command_Spell", true), "ProcessInput");
Check(Harmony.GetPatchInfo(input)?.Prefixes.Count is null or 0, "native command button remains untouched");
NativeCastChecks.Run(mana, official, Check);
VisualChecks.Run(mana, official, Check);
NativeCastChecks.Summon(mana, official, Check);
NativeCastChecks.Allied(mana, ct, workshop, Check);
ModuleChecks.Clocks(mana, Check);
Console.WriteLine($"{passed} native Mana Odyssey checks passed.");
if (ModuleChecks.Failures != 0)
{
    Console.Error.WriteLine($"{ModuleChecks.Failures} isolation checks failed.");
    Environment.ExitCode = 1;
}
// The native mod references individual Unity modules. RimWorld's test runtime
// provides those types in UnityStubs, which the game assembly also references.
static Assembly UnityFacade(AssemblyLoadContext context, AssemblyName identity)
{
    var stub = typeof(UnityEngine.Event).Assembly;
    var stubName = stub.GetName();
    var metadata = new MetadataBuilder();
    metadata.AddModule(0, metadata.GetOrAddString(identity.Name + ".dll"),
        metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
    metadata.AddAssembly(metadata.GetOrAddString(identity.Name), identity.Version, default,
        default, default, AssemblyHashAlgorithm.None);
    metadata.AddTypeDefinition(TypeAttributes.NotPublic, default, metadata.GetOrAddString("<Module>"),
        default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

    var reference = metadata.AddAssemblyReference(metadata.GetOrAddString(stubName.Name),
        stubName.Version, default, default, default, default);
    const TypeAttributes forwarder = (TypeAttributes)0x00200000;
    foreach (var type in stub.GetExportedTypes().Where(type => !type.IsNested))
    {
        metadata.AddExportedType(forwarder, metadata.GetOrAddString(type.Namespace ?? ""),
            metadata.GetOrAddString(type.Name), reference, 0);
    }

    var builder = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll),
        new MetadataRootBuilder(metadata), new BlobBuilder());
    var image = new BlobBuilder();
    builder.Serialize(image);
    using var stream = new MemoryStream(image.ToArray());
    return context.LoadFromStream(stream);
}

internal static class Stubs
{
    internal static bool RefuseVisuals, RefuseSummons, RefuseCast;
    internal static bool RefuseSmart, SmartAttempted;
    internal static readonly Dictionary<string, Action<string>> Handlers = new();
    internal static readonly List<string> Actions = new();
    internal static int HostVersion;
    public static bool Mods(ref List<ModContentPack> __result) { __result = Native64.Mods(); return false; }
    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool Player(ref int __result) { __result = 1; return false; }
    public static bool Version(ref int __result) { __result = HostVersion; return false; }
    public static bool Register(Type __0, string __1, int __2, ref string __result)
    {
        if (__0 == typeof(SmartModes))
        {
            SmartAttempted = true;
            if (RefuseSmart) { __result = "refused|probe"; return false; }
        }
        else if (__0.Assembly.GetName().Name != "ManaOdysseyMultiplayer")
            throw new Exception("Unexpected action provider");
        if (RefuseCast && __1 == "CastSpell") { __result = "refused|probe"; return false; }
        if (RefuseSummons && __1 == "SetAuto") { __result = "refused|probe"; return false; }
        __result = __1 + ":" + __2;
        Actions.Add(__result);
        return false;
    }
    public static bool Handler(string __0, Action<string> __1, ref string __result)
    {
        if (RefuseVisuals && __0 == "mana-odyssey.transient-v1") { __result = "refused|probe"; return false; }
        Handlers.Add(__0, __1);
        return Installed(ref __result);
    }
    public static bool Installed(ref string __result) { __result = "installed|probe"; return false; }
    public static bool Log(string __0) { Console.WriteLine(__0); return false; }
}
