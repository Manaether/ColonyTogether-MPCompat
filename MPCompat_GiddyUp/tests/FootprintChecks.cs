using System.Reflection;
using System.Runtime.CompilerServices;
using GiddyUp;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

internal static class FootprintChecks
{
    private static readonly List<Map> Maps = new();
    private static Func<Pawn, Pawn, bool, bool> keepsOut;
    private static bool native;
    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    internal static void Install(Harmony h, string workshop)
    {
        var mim = Assembly.LoadFrom(Path.Combine(workshop, "3092884094/1.7/Assemblies/MIM40kFactions1.6.dll"));
        var footprint = mim.GetType("MIM40kFactions.VehiclePawn.VehicleFootprint", true);
        var patches = mim.GetType("MIM40kFactions.VehiclePawn.VehicleFootprintPatches", true);
        keepsOut = AccessTools.Method(footprint, "KeepsOut").CreateDelegate<Func<Pawn, Pawn, bool, bool>>();
        h.Patch(AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps)),
            prefix: new HarmonyMethod(typeof(FootprintChecks), nameof(GameMaps)));
        // Supply the unmodified game's answer, then run MIM's actual installed postfix.
        h.Patch(AccessTools.Method(typeof(PawnUtility), nameof(PawnUtility.PawnBlockedBy)),
            prefix: new HarmonyMethod(typeof(FootprintChecks), nameof(GameCollision)),
            postfix: new HarmonyMethod(AccessTools.Method(patches, "PawnBlockedByPostfix")));
    }

    private static bool GameCollision(ref bool __result) { __result = native; return false; }
    private static bool GameMaps(ref List<Map> __result) { __result = Maps; return false; }

    internal static void Run(Action<bool,string,string> check, Pawn rider, Pawn mount)
    {
        Maps.Add(Blank<Map>());
        Maps.Add(Blank<Map>());
        var type = keepsOut.Method.DeclaringType;
        var creatures = (HashSet<ThingDef>)AccessTools.Field(type, "creatureRaces").GetValue(null);
        var bodies = (HashSet<ThingDef>)AccessTools.Field(type, "multiCellRaces").GetValue(null);
        bodies.Add(mount.def);
        creatures.Add(mount.def);
        mount.def.size = new IntVec2(1,3);
        var visitor = Fixture.Pawn(4, "Walker", 1f);
        visitor.def.size = rider.def.size = IntVec2.One;
        void Place(Pawn pawn, int x, int z, sbyte map = 0)
        {
            AccessTools.Field(typeof(Thing),"mapIndexOrState").SetValue(pawn, map);
            AccessTools.Field(typeof(Thing),"positionInt").SetValue(pawn, new IntVec3(x,0,z));
        }
        Place(mount, 50,50);
        Place(rider, 50,50);
        Place(visitor, 49,50);
        AccessTools.Field(typeof(Thing),"rotationInt").SetValue(mount, Rot4.East);
        mount.jobs = Blank<Pawn_JobTracker>();
        var job = Blank<Job>();
        job.def = new JobDef { defName = "Mounted", driverClass = typeof(GiddyUp.Jobs.JobDriver_Mounted) };
        job.targetA = rider;
        mount.jobs.curJob = job;
        var data = ExtendedDataStorage.Singleton.GetExtendedPawnData(mount);
        data.Rider = rider;
        Fixture.Host = true;
        void Test(bool ok, string description) => check(ok, description, "");
        bool Blocked(Pawn p) => PawnUtility.PawnBlockedBy(p, mount, false, true, false, true);

        Test(!keepsOut(mount,rider,false) && !keepsOut(mount,visitor,false), "MIM path planner allows exit from center and tail");
        Test(!Blocked(rider), "mounted rider may leave their own three-cell mount footprint");
        Test(!Blocked(visitor), "adjacent pawn already under the tail may leave");
        Place(visitor, 51,50);
        Test(!Blocked(visitor), "front overhang allows exit");
        Place(visitor, 50,51);
        Test(keepsOut(mount,visitor,false) && Blocked(visitor), "outsider cannot enter from beside an east-facing mount");
        AccessTools.Field(typeof(Thing),"rotationInt").SetValue(mount, Rot4.North);
        Test(!Blocked(visitor), "rotation changes covered cells");
        native = true;
        Test(Blocked(visitor), "native collision verdict survives even inside footprint");
        native = false;
        Place(visitor,50,51,1);
        Test(Blocked(visitor), "another map is not an overlap");
        Place(visitor,50,51);
        Fixture.Host = false;
        Test(Blocked(visitor), "guest leaves authoritative pathing alone");
        Fixture.Host = true;
        Fixture.Session = false;
        Test(Blocked(visitor), "single player keeps MIM collision behavior");
        Fixture.Session = true;
        creatures.Remove(mount.def);
        Test(Blocked(visitor), "vehicle hulls are not mounts");
        creatures.Add(mount.def);
        ExtendedDataStorage.isMounted.Remove(rider.thingIDNumber);
        Test(Blocked(visitor), "stale rider IDs cannot disable collision");
        ExtendedDataStorage.isMounted.Add(rider.thingIDNumber);
        mount.jobs.curJob = null;
        Test(Blocked(visitor), "unridden creature still blocks");
    }
}
