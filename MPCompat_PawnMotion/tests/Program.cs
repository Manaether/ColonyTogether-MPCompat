using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var workshop = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx, n) => File.Exists(Path.Combine(game,n.Name+".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game,n.Name+".dll")) : null;
var ct = Assembly.LoadFrom(Path.Combine(workshop,"3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Type Ct(string name) => ct.GetType("ColonyTogether." + name, true);
var capture = AccessTools.DeclaredMethod(Ct("GenericEffects"), "Shake", new[] { typeof(Pawn) });
var h = new Harmony("isolated.motion.probe");
void Stub(MethodBase method, string prefix) => h.Patch(method, prefix: new HarmonyMethod(typeof(Fixture), prefix));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), "Available"), nameof(Fixture.Yes));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), "HostApiVersion"), nameof(Fixture.Version));
Stub(AccessTools.PropertyGetter(Ct("DedicatedServer"), "On"), nameof(Fixture.Dedicated));
Stub(AccessTools.DeclaredMethod(Ct("ColonyClocks"), "MapTick", new[] { typeof(Map) }), nameof(Fixture.Clock));
Stub(AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps)), nameof(Fixture.GameMaps));
Stub(AccessTools.Method(typeof(Log), "Message", new[] { typeof(string) }), nameof(Fixture.Log));
Stub(AccessTools.Method(typeof(Log), "Error", new[] { typeof(string) }), nameof(Fixture.Log));
Stub(AccessTools.Method(typeof(Log), "Warning", new[] { typeof(string) }), nameof(Fixture.Log));
Fixture.Server = !args.Contains("--desktop");
var baseline = args.Contains("--baseline");
var unknownBuild = args.Contains("--unknown-build");
if (!baseline)
{
    var dll = Assembly.LoadFrom(Path.GetFullPath("../Assemblies/MPCompat_PawnMotion.dll"));
    RuntimeHelpers.RunClassConstructor(dll.GetType("MPCompat_PawnMotion.Startup", true).TypeHandle);
}
int checks = 0, failed = 0;
void Check(bool ok,string label)
{
    checks++;
    if(!ok) failed++;
    Console.WriteLine((ok ? "OK " : "FAIL ") + label);
}
if (!baseline)
{
    const string patchOwner = "mpcompat.pawnmotion";
    bool HasMotionPostfix(MethodBase method) =>
        Harmony.GetPatchInfo(method)?.Postfixes.Any(patch => patch.owner == patchOwner) == true;

    var impulse = AccessTools.DeclaredMethod(typeof(JitterHandler), "AddOffset", new[] { typeof(float), typeof(float) });
    var expectHooks = Fixture.Server && !unknownBuild;
    Check(HasMotionPostfix(capture) == expectHooks, "motion sample hook matches role and build");
    Check(HasMotionPostfix(impulse) == expectHooks, "impulse hook matches role and build");
}
var read = capture.CreateDelegate<Func<Pawn,Vector3>>();
var (p, impact) = Fixture.Create(0);
var (q, second) = Fixture.Create(1);
Fixture.Ticks[0] = 100;
Fixture.Ticks[1] = 900;
Check(read(p) == Vector3.zero, "idle position has no offset");
impact.AddOffset(0.5f,315f);
var start = read(p);
Check(Math.Abs(start.x + .247487f) < .00001f && Math.Abs(start.z - .247487f) < .00001f, "first melee jolt is preserved");
var visible = new JitterHandler();
visible.AddOffset(start.magnitude,315f);
visible.ProcessPostTickVisuals(19);
Check(visible.CurrentOffset != Vector3.zero,"a full recoil is still visible on tick 19");
visible.ProcessPostTickVisuals(1);
Check(visible.CurrentOffset == Vector3.zero, "RimWorld finishes this recoil on tick 20");
Fixture.Ticks[0] = 119;
Check(read(p) != Vector3.zero, "no early cutoff");
second.AddOffset(0.5f,315f);
Check(read(q) == start, "equal hit on another pawn remains visible");
Fixture.Ticks[0] = 150;
if (!Fixture.Server || unknownBuild)
{
    Check(read(p) == start, "inactive module leaves the native sample unchanged");
    Console.WriteLine($"{checks-failed}/{checks} checks passed");
    return failed;
}
Check(read(p) == Vector3.zero, "a later pawn refresh cannot repeat an expired offscreen jolt");
Check(impact.CurrentOffset == start, "network guard leaves the host drawer untouched");
Check(read(q) == start, "advancing one colony does not expire the other colony's paused effect");
Fixture.Ticks[0] = 220;
Check(read(p) == Vector3.zero, "several refreshes cannot revive the same hit");
impact.AddOffset(.5f,315f);
Check((read(p)-start).sqrMagnitude < 0.000001f, "fresh hit in the same direction is sent");
Fixture.Ticks[0] = 240;
Check(read(p) == Vector3.zero, "a later hit gets its own expiration");
Fixture.Ticks[1] = 921;
Check(read(q) == Vector3.zero, "independent colony expires on its own time");
Fixture.Ticks[1] = 120;
Check(read(q) == start, "clock rewind invalidates old tracking");

// Apply a fresh motion and a later refresh through CT's actual guest-side receiver.
// Only the clock and the lookup of the matching object are supplied by the fixture.
var guest = Fixture.Create(0);
Fixture.Replica = guest.Item1;
Fixture.Replica.thingIDNumber = 21;
Stub(AccessTools.DeclaredMethod(Ct("GenericReplica"),"Known",new[] { typeof(int) }),nameof(Fixture.Known));
Stub(AccessTools.DeclaredMethod(Ct("MmoClock"),"MapTickOf",new[] { typeof(int),typeof(int) }),nameof(Fixture.ReceivedTick));
Stub(AccessTools.DeclaredMethod(Ct("GenericEffects"),"DisplayTickOn",new[] { typeof(int) }),nameof(Fixture.ShownTick));
var packetType = Ct("PawnMotion");
var apply = AccessTools.DeclaredMethod(Ct("GenericEffects"),"HostShake",new[]{packetType,typeof(int)});
void Deliver(Vector3 offset, int tick)
{
    var packet = RuntimeHelpers.GetUninitializedObject(packetType);
    AccessTools.PropertySetter(packetType,"Id").Invoke(packet,new object[]{21});
    AccessTools.PropertySetter(packetType,"ShakeX").Invoke(packet,new object[]{offset.x});
    AccessTools.PropertySetter(packetType,"ShakeZ").Invoke(packet,new object[]{offset.z});
    Fixture.Display = tick;
    apply.Invoke(null,new object[]{packet,tick});
}
Fixture.Ticks[0] = 300;
impact.AddOffset(.5f,315f);
Deliver(read(p),300);
Check(guest.Item2.CurrentOffset.magnitude > .34f, "a real hit reaches the replica");
guest.Item2.ProcessPostTickVisuals(20);
Check(guest.Item2.CurrentOffset == Vector3.zero, "guest settles before a later refresh");
Fixture.Ticks[0] = 350;
Deliver(read(p),350);
Check(guest.Item2.CurrentOffset == Vector3.zero, "guest remains still after an unrelated refresh");
impact.AddOffset(.5f,315f);
Deliver(read(p),351);
Check(guest.Item2.CurrentOffset.magnitude > .34f, "an identical new hit still reaches the replica");

Console.WriteLine($"{checks-failed}/{checks} checks passed");
return failed;

static class Fixture
{
    internal static Pawn Replica;
    internal static int Display;
    public static bool Known(int __0, ref Thing __result) { __result = __0 == 21 ? Replica : null; return false; }
    public static bool ReceivedTick(int __1, ref int __result) { __result = __1; return false; }
    public static bool ShownTick(ref int __result) { __result = Display; return false; }
    internal static bool Server;
    internal static readonly int[] Ticks = new int[2];
    private static readonly List<Map> Maps = new() { Blank<Map>(), Blank<Map>() };
    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool Version(ref int __result) { __result = 11; return false; }
    public static bool Dedicated(ref bool __result) { __result = Server; return false; }
    public static bool GameMaps(ref List<Map> __result) { __result = Maps; return false; }
    public static bool Clock(Map __0, ref int __result) { __result = Ticks[Maps.IndexOf(__0)]; return false; }
    public static bool Log(string __0) { Console.WriteLine(__0); return false; }
    internal static (Pawn, JitterHandler) Create(sbyte index)
    {
        var pawn = Blank<Pawn>();
        var drawer = Blank<Pawn_DrawTracker>();
        var jitter = new JitterHandler();
        AccessTools.Field(typeof(Pawn_DrawTracker), "jitterer").SetValue(drawer,jitter);
        AccessTools.Field(typeof(Pawn), "drawer").SetValue(pawn,drawer);
        AccessTools.Field(typeof(Thing),"mapIndexOrState").SetValue(pawn,index);
        return (pawn,jitter);
    }
}
