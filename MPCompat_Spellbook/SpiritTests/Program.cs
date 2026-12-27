using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_Spellbook;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME to the RimWorld folder.");
AssemblyLoadContext.Default.Resolving += (ctx, name) => File.Exists(Path.Combine(game,name.Name+".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")) : null;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("OK " + label); }
T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
var shim = new Harmony("isolated.spirits");
void Patch(MethodInfo method, string prefix) => shim.Patch(method, prefix: new HarmonyMethod(typeof(Fake), prefix));
Patch(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), nameof(Fake.No));
Patch(AccessTools.PropertyGetter(typeof(Multiplayer), "Available"), nameof(Fake.No));
var orders = typeof(Startup).Assembly.GetType("MPCompat_Spellbook.SpiritOrders", true);
RuntimeHelpers.RunClassConstructor(orders.TypeHandle);
var supported = AccessTools.Method(orders, "Supported").CreateDelegate<Func<string,bool>>();
var shape = AccessTools.Method(orders, "SupportedShape").CreateDelegate<Func<Ability,bool>>();
var resolve = AccessTools.Method(orders, "Resolve").CreateDelegate<Func<IEnumerable<Ability>,Pawn,int,string,Ability>>();
var pawn = Blank<Pawn>();
var other = Blank<Pawn>();
var pack = Blank<ModContentPack>();
AccessTools.Field(typeof(ModContentPack),"packageIdPlayerFacingInt").SetValue(pack,"redaquasurfer.spirits");
var a = Blank<Ability>();
a.pawn = pawn;
a.Id = 321;
a.def = Blank<AbilityDef>();
a.def.modContentPack = pack;
a.def.gizmoClass = typeof(Command_Ability);
foreach (string name in new[]{"REDS_Invisibility","REDS_InvisibilityOff","REDS_Invisibility_R","REDS_InvisibilityOff_R"})
{
    a.def.defName = name;
    Check(supported(name) && shape(a) && resolve(new[]{a},pawn,321,name) == a, name);
}
Check(!supported("REDS_Invisibility_RR") && !supported("REDS_Refresh") && !supported(null), "closed list");
Check(resolve(new[]{a},other,321,a.def.defName) == null && resolve(new[]{a},pawn,320,a.def.defName) == null, "wrong pawn or stale id");
Check(resolve(new[]{a},pawn,321,"REDS_Invisibility") == null && resolve(new[]{a,a},pawn,321,a.def.defName) == null, "mismatched def and ambiguous id");
a.def.targetRequired = true;
Check(!shape(a), "targeted abilities excluded");
a.def.targetRequired = false;
a.def.groupAbility = true;
Check(!shape(a), "grouped abilities excluded");
a.def.groupAbility = false;
a.def.modContentPack = null;
Check(!shape(a), "foreign definitions excluded");
a.def.modContentPack = pack;
var matches = AccessTools.Method(orders, "Matches").CreateDelegate<Func<Ability,bool>>();
var tracker = Blank<VerbTracker>();
var verb = Blank<Verb_CastAbility>();
verb.caster = pawn;
verb.ability = a;
verb.verbProps = Blank<VerbProperties>();
verb.verbProps.isPrimary = true;
verb.verbProps.nonInterruptingSelfCast = true;
verb.verbProps.targetParams = Blank<TargetingParameters>();
verb.verbProps.targetParams.canTargetSelf = true;
AccessTools.Field(typeof(VerbTracker),"verbs").SetValue(tracker,new List<Verb> { verb });
AccessTools.Field(typeof(Ability),"verbTracker").SetValue(a,tracker);
Check(matches(a), "non-interrupting self verb bound to the granted ability");
verb.caster = other;
Check(!matches(a), "wrong caster rejected");
verb.caster = pawn;
verb.verbProps.targetable = true;
Check(!matches(a), "targetable verb rejected");
verb.verbProps.targetable = false;
verb.verbProps.nonInterruptingSelfCast = false;
Check(!matches(a), "job-based verb rejected");
verb.verbProps.nonInterruptingSelfCast = true;
var cast = AccessTools.Method(orders,"CastSpiritSelf").CreateDelegate<Func<Pawn,int,int,string,string>>();
Check(cast(pawn,123,321,a.def.defName).Length != 0, "offline action refused");
// Exercise Harmony's real skip semantics with CT's bool-prefix signature on the
// installed command. A fake guest sender never touches a real game or transport.
var input = AccessTools.DeclaredMethod(typeof(Command_Ability),"ProcessInput");
Patch(input,nameof(Fake.NativeRelay));
shim.Patch(input,prefix:new HarmonyMethod(typeof(Fake),nameof(Fake.First)) {priority=Priority.First});
var command = Blank<Command_Ability>();
AccessTools.Field(typeof(Command_Ability),"ability").SetValue(command,a);
Fake.Send = true;
command.ProcessInput(null);
Check(Fake.Sent == 1 && Fake.Native == 0,"first prefix suppresses native bool relay");
Fake.Send = false;
command.ProcessInput(null);
Check(Fake.Sent == 1 && Fake.Native == 1,"native fallback runs once");
public static class Fake
{
    public static bool Send;
    public static int Native,Sent;
    public static bool No(ref bool __result) { __result=false; return false; }
    public static bool NativeRelay(Command __instance,object[] __args) { Native++;return false; }
    public static bool First(Command_Ability __instance) { if (!Send) return true; Sent++;return false; }
}
