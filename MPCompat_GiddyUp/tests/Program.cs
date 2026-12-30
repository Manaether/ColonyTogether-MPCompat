using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using GiddyUp;
using GiddyUpCore.Core;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    var path = Path.Combine(game, name.Name + ".dll");
    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
};

var harmony = new Harmony("isolated.giddyup.probe");
void Stub(MethodBase method, string prefix) => harmony.Patch(method, prefix: new HarmonyMethod(typeof(Fixture), prefix));
foreach (var property in new[] { "Available", "InSession", "IsHost" })
    Stub(AccessTools.PropertyGetter(typeof(Multiplayer), property), nameof(Fixture.Flag));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), "HostApiVersion"), nameof(Fixture.ApiVersion));
Stub(AccessTools.Method(typeof(Log), "Message", new[] { typeof(string) }), nameof(Fixture.Log));
Stub(AccessTools.Method(typeof(Log), "Error", new[] { typeof(string) }), nameof(Fixture.Log));

Stub(AccessTools.PropertyGetter(typeof(Pawn_DrawTracker), nameof(Pawn_DrawTracker.DrawPos)), nameof(Fixture.MountDrawPosition));
Stub(AccessTools.Method(typeof(GenMapUI), nameof(GenMapUI.LabelDrawPosFor), new[] { typeof(Thing), typeof(float) }), nameof(Fixture.LabelPosition));
Stub(AccessTools.Method(typeof(GenMapUI), nameof(GenMapUI.DrawPawnLabel), new[]
{
    typeof(Pawn), typeof(Vector2), typeof(float), typeof(float), typeof(Dictionary<string, string>),
    typeof(GameFont), typeof(bool), typeof(bool)
}), nameof(Fixture.DrawLabel));

bool withMim = args.Contains("--mim");
if (withMim) FootprintChecks.Install(harmony, Environment.GetEnvironmentVariable("RW_WS"));
var olderApi = args.Contains("--older-api");
Fixture.Version = olderApi ? 10 : 11;
var compatibility = Path.GetFullPath("../Assemblies/MPCompat_GiddyUp.dll");
if (!args.Contains("--baseline") && !File.Exists(compatibility))
    throw new FileNotFoundException("Build the compatibility assembly first.", compatibility);
if (!args.Contains("--baseline"))
{
    var startup = Assembly.LoadFrom(compatibility).GetType("MPCompat_GiddyUp.Startup", throwOnError: true);
    RuntimeHelpers.RunClassConstructor(startup.TypeHandle);
}

var storage = new ExtendedDataStorage(null);
AccessTools.PropertySetter(typeof(ExtendedDataStorage), nameof(ExtendedDataStorage.Singleton)).Invoke(null, new object[] { storage });
var rider = Fixture.Pawn(1, "Rider", 1f);
var redmaw = Fixture.Pawn(2, "Redmaw", 2.6f);
var yak = Fixture.Pawn(3, "Yak", 2.7f);
const float emptyRedmawScan = -0.799999952f;
const float emptyYakScan = -0.850000024f;
const float localRedmawOffset = 0.685859375f;
const float localYakOffset = 0.71875f;
var data = storage.GetExtendedPawnData(rider);
data.Mount = redmaw;
data.drawOffset = emptyRedmawScan;
ModSettings_GiddyUp.offsetCache = new()
{
    ["Redmaw/0"] = localRedmawOffset,
    ["Yak/0"] = localYakOffset
};
var failures = 0;
var checks = 0;

float RenderZ(Pawn mount, Rot4 rotation) => MountedRiderRenderNodeUtility.GetMountedRiderOffset(rider, mount, rotation).z;
if (olderApi)
{
    Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "earlier CT API keeps the recorded offset");
    return failures == 0 ? 0 : 1;
}

Near(localRedmawOffset, RenderZ(redmaw, Rot4.North), "guest Redmaw rider offset");
Near(emptyRedmawScan, data.drawOffset, "guest rendering preserves the serialized offset field");

Fixture.Host = true;
Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "host keeps the recorded offset");
Fixture.Host = false;
Fixture.Session = false;
Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "single player keeps the recorded offset");
Fixture.Session = true;
Fixture.Available = false;
Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "unavailable CT API keeps the recorded offset");
Fixture.Available = true;
ModSettings_GiddyUp.offsetCache = null;
Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "uninitialized texture cache keeps the recorded offset");
ModSettings_GiddyUp.offsetCache = new() { ["OtherMount/0"] = localRedmawOffset };
Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "missing mount texture cache entry keeps the recorded offset");
ModSettings_GiddyUp.offsetCache["Redmaw/0"] = localRedmawOffset;

// The same kind can have different artwork and saddle heights at each age.
var adult = Fixture.Pawn(5, "ThreeStages", 1.2f);
adult.kindDef.lifeStages.Add(new PawnKindLifeStage { bodyGraphicData = new GraphicData { drawSize = new Vector2(1.9f,1.9f) } });
adult.kindDef.lifeStages.Add(redmaw.kindDef.lifeStages[0]);
adult.ageTracker = (Pawn_AgeTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_AgeTracker));
var age = AccessTools.Field(typeof(Pawn_AgeTracker), "cachedLifeStageIndex");
age.SetValue(adult.ageTracker, 2);
ModSettings_GiddyUp.offsetCache["ThreeStages/0"] = 0.3f;
ModSettings_GiddyUp.offsetCache["ThreeStages/2"] = localRedmawOffset;
data.Mount = adult;
Near(localRedmawOffset, RenderZ(adult, Rot4.East), "adult uses its own life stage");
age.SetValue(adult.ageTracker, 1);
Near(emptyRedmawScan, RenderZ(adult, Rot4.East), "height mismatch preserves offset after a life stage change");
age.SetValue(adult.ageTracker, 4);
Near(emptyRedmawScan, RenderZ(adult, Rot4.East), "missing life stage is safe");
data.Mount = redmaw;
foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, 0f, emptyRedmawScan })
{
    ModSettings_GiddyUp.offsetCache["Redmaw/0"] = invalid;
    Near(emptyRedmawScan, RenderZ(redmaw, Rot4.North), "invalid local height ignored " + invalid);
}
ModSettings_GiddyUp.offsetCache["Redmaw/0"] = localRedmawOffset;
Near(localRedmawOffset, RenderZ(redmaw, Rot4.West), "restored local cache is used");

data.drawOffset = -0.6f;
Near(-0.6f, RenderZ(redmaw, Rot4.North), "unrelated negative offset is preserved");
data.drawOffset = 0.42f;
Near(0.42f, RenderZ(redmaw, Rot4.North), "valid positive offset is preserved");
data.drawOffset = -1f;
Near(0f, RenderZ(redmaw, Rot4.North), "native unset sentinel is preserved");

data.Mount = yak;
data.drawOffset = emptyYakScan;
ModSettings_GiddyUp.offsetCache["Yak/0"] = localYakOffset;
Near(localYakOffset, RenderZ(yak, Rot4.North), "guest yak rider offset uses its own texture cache entry");

data.Mount = redmaw;
data.drawOffset = emptyRedmawScan;
redmaw.def.modExtensions = new()
{
    new DrawingOffset
    {
        northOffset = new Vector3(1f, 2f, 0.38f),
        eastOffset = new Vector3(3f, 4f, -0.17f)
    }
};
var north = MountedRiderRenderNodeUtility.GetMountedRiderOffset(rider, redmaw, Rot4.North);
var east = MountedRiderRenderNodeUtility.GetMountedRiderOffset(rider, redmaw, Rot4.East);
Near(1f, north.x, "north custom X offset");
Near(2f, north.y, "north custom Y offset");
Near(1.065859375f, north.z, "north custom Z offset combines with local mount height");
Near(3f, east.x, "east custom X offset");
Near(4f, east.y, "east custom Y offset");
Near(0.515859375f, east.z, "east custom Z offset combines with local mount height");

var giddyUp = typeof(ExtendedPawnData).Assembly;
var drawOffset = AccessTools.Method(giddyUp.GetType("GiddyUp.Harmony.Pawn_DrawTracker_DrawPos", true), "DrawOffset");
var offsetLabel = AccessTools.Method(giddyUp.GetType("GiddyUp.Harmony.Patch_DrawPawnGUIOverlay", true), "OffsetLabel");
var tracker = Fixture.Tracker(rider);
Fixture.MountTracker = Fixture.Tracker(redmaw);
AccessTools.Field(typeof(Pawn), "drawer").SetValue(redmaw, Fixture.MountTracker);
rider.Rotation = Rot4.East;
var drawPos = (Vector3)drawOffset.Invoke(null, new object[] { tracker });
Near(13f, drawPos.x, "draw-position hook preserves the mount X and custom rotation");
Near(24.01f, drawPos.y, "draw-position hook preserves the mount Y and native draw altitude");
Near(30.515859375f, drawPos.z, "draw-position hook lifts the guest rider");
var overlay = (PawnUIOverlay)RuntimeHelpers.GetUninitializedObject(typeof(PawnUIOverlay));
AccessTools.Field(typeof(PawnUIOverlay), "pawn").SetValue(overlay, rider);
ExtendedDataStorage.isMounted.Add(rider.thingIDNumber);
_ = offsetLabel.Invoke(null, new object[] { overlay });
Near(-1.435859375f, Fixture.LabelOffset, "label hook corrects the guest vertical label position");
Near(emptyRedmawScan, data.drawOffset, "draw position and label preserve the serialized offset field");

Fixture.Host = true;
drawPos = (Vector3)drawOffset.Invoke(null, new object[] { tracker });
Near(29.03f, drawPos.z, "host draw position remains native");
_ = offsetLabel.Invoke(null, new object[] { overlay });
Near(0.049999952f, Fixture.LabelOffset, "host label position remains native");

Fixture.Host = false;
Fixture.LabelOffset = float.NaN;
ExtendedDataStorage.isMounted.Remove(rider.thingIDNumber);
var nativeLabel = (bool)offsetLabel.Invoke(null, new object[] { overlay });
Check(nativeLabel && float.IsNaN(Fixture.LabelOffset), "unmounted rider follows native label handling");
ExtendedDataStorage.isMounted.Add(rider.thingIDNumber);

if (withMim) FootprintChecks.Run(Check, rider, redmaw);
Console.WriteLine($"{checks - failures}/{checks} checks passed");
return failures == 0 ? 0 : 1;

void Check(bool condition, string name, string detail = "")
{
    checks++;
    if (!condition)
    {
        Console.Error.WriteLine("FAIL " + name + detail);
        failures++;
        return;
    }
    Console.WriteLine("OK " + name);
}

void Near(float expected, float actual, string name) =>
    Check(float.IsFinite(actual) && Math.Abs(expected - actual) <= 0.00001f, name,
        FormattableString.Invariant($": expected {expected:R}, got {actual:R}"));

static class Fixture
{
    internal static bool Available = true, Session = true, Host;
    internal static int Version = 11;
    internal static Pawn_DrawTracker MountTracker;
    internal static float LabelOffset = float.NaN;

    internal static Pawn_DrawTracker Tracker(Pawn pawn)
    {
        var tracker = (Pawn_DrawTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_DrawTracker));
        AccessTools.Field(typeof(Pawn_DrawTracker), "pawn").SetValue(tracker, pawn);
        return tracker;
    }

    public static bool MountDrawPosition(Pawn_DrawTracker __instance, ref Vector3 __result)
    {
        if (__instance != MountTracker)
            throw new Exception("Only the mount draw position should be read");
        __result = new Vector3(10f, 20f, 30f);
        return false;
    }

    public static bool LabelPosition(float __1, ref Vector2 __result)
    {
        LabelOffset = __1;
        __result = Vector2.zero;
        return false;
    }

    public static bool DrawLabel() => false;

    internal static Pawn Pawn(int id, string name, float height)
    {
        var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        pawn.thingIDNumber = id;
        // BuildableDef's constructor loads game textures, which are outside this probe.
        pawn.def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        pawn.def.defName = name;
        pawn.kindDef = new PawnKindDef
        {
            defName = name,
            race = pawn.def,
            lifeStages = new()
            {
                new PawnKindLifeStage { bodyGraphicData = new GraphicData { drawSize = new Vector2(height, height) } }
            }
        };
        return pawn;
    }

    public static bool Flag(MethodBase __originalMethod, ref bool __result)
    {
        __result = __originalMethod.Name switch
        {
            "get_Available" => Available,
            "get_InSession" => Session,
            "get_IsHost" => Host,
            _ => throw new ArgumentOutOfRangeException(nameof(__originalMethod))
        };
        return false;
    }

    public static bool ApiVersion(ref int __result)
    {
        __result = Version;
        return false;
    }

    public static bool Log(string __0)
    {
        Console.WriteLine(__0);
        return false;
    }
}
