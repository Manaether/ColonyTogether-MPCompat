using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using RimWorld;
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
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.InSession)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.IsHost)), nameof(Stubs.Host));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.Supports), new[] { typeof(string) }), nameof(Stubs.Yes));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RegisterAction),
    new[] { typeof(Type), typeof(string), typeof(int), typeof(ActionPolicy) }), nameof(Stubs.Register));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Message), new[] { typeof(string) }), nameof(Stubs.Log));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Warning), new[] { typeof(string) }), nameof(Stubs.Log));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }), nameof(Stubs.Log));
Stub(AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Map)), nameof(Stubs.MapOf));
Stub(AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned)), nameof(Stubs.Yes));

var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
var otherMap = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
map.info = new MapInfo();
map.info.Size = new IntVec3(50, 1, 50);
otherMap.info = new MapInfo();
otherMap.info.Size = map.info.Size;
Stubs.Map = map;
var caster = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
var otherPawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
var casterTarget = new LocalTargetInfo(caster);
var otherTarget = new LocalTargetInfo(otherPawn);
var point = new LocalTargetInfo(new IntVec3(12, 0, 15));
var outside = new LocalTargetInfo(new IntVec3(50, 0, 15));
var none = LocalTargetInfo.Invalid;

Check(CastRelay.ValidAim("Self", caster, map, casterTarget, none), "self cast accepts only the caster as target");
Check(!CastRelay.ValidAim("Self", caster, map, otherTarget, none), "self cast refuses a different pawn");
Check(!CastRelay.ValidAim("Self", caster, map, casterTarget, point), "self cast refuses an extra target");
Check(CastRelay.ValidAim("Point", caster, map, point, none), "point cast accepts an in-bounds cell");
Check(!CastRelay.ValidAim("Point", caster, map, outside, none), "point cast refuses an out-of-bounds cell");
Check(!CastRelay.ValidAim("Point", caster, map, otherTarget, none), "point cast refuses a Thing target");
Check(!CastRelay.ValidAim("Point", caster, map, point, point), "point cast refuses an extra target");
Check(!CastRelay.ValidAim("Unknown", caster, map, point, none), "unrecognized aim is refused");
Check(CastRelay.ValidAim("Thing", caster, map, otherTarget, none), "Thing aim accepts a spawned Thing on the caster's map");
Check(!CastRelay.ValidAim("Thing", caster, otherMap, otherTarget, none), "Thing aim refuses a target on another map");
Check(CastRelay.ValidAim("Line", caster, map, point, new LocalTargetInfo(new IntVec3(22, 0, 22))), "line aim accepts two in-bounds cells");
Check(!CastRelay.ValidAim("Line", caster, map, point, outside), "line aim refuses an out-of-bounds end");

Check(!CastRelay.Install(typeof(Pawn).Assembly), "installation declines unrelated assembly");
Check(CastRelay.Install(mana), "relay binds against the installed Mana Odyssey binary with a stubbed multiplayer API");
Check(Stubs.Registrations == 1, "relay registers one authoritative cast action");
var command = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.Command_Spell", true), "ProcessInput");
var order = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.ManaAim", true), "Order");
bool Hooked(MethodInfo method) => Harmony.GetPatchInfo(method)?.Prefixes
    .Any(patch => patch.PatchMethod.DeclaringType == typeof(CastRelay)) == true;
Check(Hooked(command) && Hooked(order), "patches are installed on the actual Mana Odyssey command and order methods");

Check(CastRelay.Cast(caster, map, "MO_Spell_Mana_ManaShield", 0, casterTarget, none) < 0, "guest cannot invoke the authoritative handler directly");
Stubs.IsHost = true;
Check(CastRelay.Cast(caster, otherMap, "MO_Spell_Mana_ManaShield", 0, casterTarget, none) < 0, "host refuses a stale caster map");
Stub(AccessTools.PropertyGetter(typeof(UnityData), nameof(UnityData.IsInMainThread)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.Dead)), nameof(Stubs.No));
Stub(AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.Downed)), nameof(Stubs.No));
Stub(AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Faction)), nameof(Stubs.FactionOf));
Stub(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)), nameof(Stubs.FactionOf));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.CanControl)), nameof(Stubs.Permission));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RequestAction)), nameof(Stubs.Send));

Stubs.Faction = new Faction { def = new FactionDef { isPlayer = true } };
var coreType = mana.GetType("ManaOdyssey.Core.CompManaCore", true);
var manaType = mana.GetType("ManaOdyssey.CompManaCast", true);
AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(caster, new List<ThingComp>
{
    (ThingComp)RuntimeHelpers.GetUninitializedObject(coreType),
    (ThingComp)RuntimeHelpers.GetUninitializedObject(manaType)
});
var spellType = mana.GetType("ManaOdyssey.SpellDef", true);
var castType = mana.GetType("ManaOdyssey.SpellCast", true);
var contextType = mana.GetType("ManaOdyssey.SpellContext", true);
var spell = (Def)RuntimeHelpers.GetUninitializedObject(spellType);
spell.defName = "MO_Spell_Mana_ManaShield";
var cast = RuntimeHelpers.GetUninitializedObject(castType);
var aim = AccessTools.Field(castType, "aim");
aim.SetValue(cast, Enum.Parse(aim.FieldType, "Self"));
AccessTools.Field(spellType, "cast").SetValue(spell, cast);
AccessTools.Method(typeof(DefDatabase<>).MakeGenericType(spellType), "Add", new[] { spellType })
    .Invoke(null, new object[] { spell });
Stubs.Context = RuntimeHelpers.GetUninitializedObject(contextType);
AccessTools.Field(contextType, "caster").SetValue(Stubs.Context, caster);
AccessTools.Field(contextType, "spell").SetValue(Stubs.Context, spell);
Stub(AccessTools.DeclaredMethod(coreType, "LevelOf", new[] { spellType }), nameof(Stubs.Learned));
Stub(AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.Artefacts.Artefact", true), "For"), nameof(Stubs.Skip));
var utility = mana.GetType("ManaOdyssey.ManaCastUtility", true);
Stub(AccessTools.DeclaredMethod(utility, "CanCast"), nameof(Stubs.CanCast));
Stub(AccessTools.DeclaredMethod(utility, "ContextFor"), nameof(Stubs.ContextFor));
Stub(AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.ManaAim", true), "CanAim"), nameof(Stubs.Yes));
harmony.Patch(order, prefix: new HarmonyMethod(typeof(Stubs), nameof(Stubs.ObserveOrder)) { priority = Priority.Last });

// The normal button and Spellbook call the same ProcessInput method. Simulate
// a second relay at default priority and the game's immediate self-aim callback.
Stubs.IsHost = false;
Stubs.Order = order;
Stub(command, nameof(Stubs.NativeButton));
Stub(AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.ManaAim", true), "Begin"), nameof(Stubs.AimSelf));
var button = (Command)RuntimeHelpers.GetUninitializedObject(command.DeclaringType);
AccessTools.Field(command.DeclaringType, "pawn").SetValue(button, caster);
AccessTools.Field(command.DeclaringType, "spell").SetValue(button, spell);
button.ProcessInput(null);
Check(Stubs.Buttons == 0 && Stubs.Sends == 1, "one self-cast click sends one request and skips the generic gizmo relay");
Check(Stubs.Payload is [Pawn sent, Map sentMap, "MO_Spell_Mana_ManaShield", 0, LocalTargetInfo sentTarget, LocalTargetInfo sentEnd] &&
    ReferenceEquals(sent, caster) && ReferenceEquals(sentMap, map) && sentTarget.Thing == caster && !sentEnd.IsValid &&
    Stubs.HostOrders == 0, "guest native order submits the typed payload without executing locally");

Stubs.IsHost = true;
Stubs.Control = false;
Check(CastRelay.Cast(caster, map, spell.defName, 0, casterTarget, none) < 0 && Stubs.HostOrders == 0, "host refuses a caster outside the sender's control");
Stubs.Control = true;
Check(CastRelay.Cast(caster, map, spell.defName, 98, casterTarget, none) < 0 && Stubs.HostOrders == 0, "host refuses a forged source ID");
Stubs.AvailableSpell = false;
Check(CastRelay.Cast(caster, map, spell.defName, 0, casterTarget, none) < 0 && Stubs.HostOrders == 0, "native cast validation can refuse the host request");
Stubs.AvailableSpell = true;
Check((int)AccessTools.Method(typeof(CastRelay), nameof(CastRelay.Cast)).Invoke(null, Stubs.Payload) == 1 &&
    Stubs.HostOrders == 1 && Stubs.HostTarget.Thing == caster, "host accepts the guest payload and enters the native order exactly once");

// Pall of Smog is the smoke variant of the cloud spell.
var smog = (Def)RuntimeHelpers.GetUninitializedObject(spellType);
smog.defName = "MO_Spell_Cloud_Shade";
var smogCast = RuntimeHelpers.GetUninitializedObject(castType);
aim.SetValue(smogCast, Enum.Parse(aim.FieldType, "Point"));
AccessTools.Field(spellType, "cast").SetValue(smog, smogCast);
AccessTools.Method(typeof(DefDatabase<>).MakeGenericType(spellType), "Add", new[] { spellType })
    .Invoke(null, new object[] { smog });
AccessTools.Field(contextType, "spell").SetValue(Stubs.Context, smog);
Stubs.IsHost = false;
order.Invoke(null, new object[] { Stubs.Context, point, none });
Check(Stubs.Payload is [Pawn, Map, "MO_Spell_Cloud_Shade", 0, LocalTargetInfo cell, LocalTargetInfo] &&
    cell.Cell == point.Cell && Stubs.Sends == 2 && Stubs.HostOrders == 1, "Pall of Smog preserves the spell and aimed cell");
Stubs.IsHost = true;
Check(CastRelay.Cast(caster, map, smog.defName, 0, outside, none) < 0 && Stubs.HostOrders == 1, "host rejects an invalid point before ordering");
Check((int)AccessTools.Method(typeof(CastRelay), nameof(CastRelay.Cast)).Invoke(null, Stubs.Payload) == 1 &&
    Stubs.HostOrders == 2 && Stubs.HostTarget.Cell == point.Cell, "host passes a valid point to the native order");
Console.WriteLine($"{passed} Mana Odyssey cast relay checks passed.");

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
    internal static Map Map;
    internal static bool IsHost;
    internal static int Registrations, Buttons, Sends;
    internal static MethodInfo Order;
    public static bool NativeButton() { Buttons++; return false; }
    public static bool AimSelf(Pawn __0)
    {
        Order.Invoke(null, new object[] { Context, new LocalTargetInfo(__0), LocalTargetInfo.Invalid });
        return false;
    }
    internal static int HostOrders;
    internal static bool Control = true;
    internal static bool AvailableSpell = true;
    internal static Faction Faction;
    internal static object Context;
    internal static object[] Payload;
    internal static LocalTargetInfo HostTarget;

    public static bool No(ref bool __result) { __result = false; return false; }
    public static bool Permission(ref bool __result) { __result = Control; return false; }
    public static bool FactionOf(ref Faction __result) { __result = Faction; return false; }
    public static bool Learned(ref int __result) { __result = 1; return false; }
    public static bool CanCast(ref bool __result) { __result = AvailableSpell; return false; }
    public static bool ContextFor(ref object __result) { __result = Context; return false; }
    public static bool Skip() => false;

    public static bool Send(object[] __2)
    {
        Sends++;
        Payload = __2;
        return false;
    }

    public static bool ObserveOrder(LocalTargetInfo __1)
    {
        if (!IsHost)
            throw new InvalidOperationException("The guest reached the effect boundary.");
        HostOrders++;
        HostTarget = __1;
        return false;
    }

    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool Host(ref bool __result) { __result = IsHost; return false; }
    public static bool Version(ref int __result) { __result = 11; return false; }
    public static bool Register(ref string __result)
    {
        Registrations++;
        __result = "installed|isolated-mana-probe";
        return false;
    }
    public static bool Log() => false;
    public static bool MapOf(ref Map __result) { __result = Map; return false; }
}
