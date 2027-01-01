using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using Verse;
using Verse.AI;

internal static class TransitChecks
{
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static Type Vif(string name) => Bridge.Vif("VehicleInteriorFramework.ConnectedMaps." + name);
    private static List<Map> maps;
    private static IList route;
    private static PathFinder finder;
    private static PathRequest pending;
    private static bool Maps(ref List<Map> __result) { __result = maps; return false; }
    private static bool Route(ref object __result) { __result = route; return false; }
    private static bool Valid(ref bool __result) { __result = true; return false; }
    private static bool Skip() => false;

    // Avoid the live grid and movement engine. Keep RimWorld's actual request factory,
    // queue preparation, VIF transit loop and ColonyTogether's pocket clock.
    private static bool Request(LocalTargetInfo __0, PathEndMode __1)
    {
        pending = finder.CreateRequest(new IntVec3(3, 0, 2), __0, null,
            default(TraverseParms), default(PathFinderCostTuning), __1);
        finder.PushRequest(pending);
        return false;
    }

    internal static void Run(Harmony h, Map exterior, Map cabin, Action<bool,string> check)
    {
        maps = new() { exterior, cabin };
        var global = AccessTools.Field(typeof(TickManager), "ticksGameInt");
        var graph = Vif("InteriorGraph");
        var patches = new List<MethodInfo>();
        void Stub(MethodInfo method, string prefix)
        {
            h.Patch(method, prefix: new HarmonyMethod(typeof(TransitChecks), prefix));
            patches.Add(method);
        }
        try
        {
            Stub(AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps)), nameof(Maps));
            Stub(AccessTools.PropertyGetter(graph, "TopologyRevision"), nameof(Skip));
            Stub(AccessTools.DeclaredMethod(graph, "Route"), nameof(Route));
            Stub(AccessTools.DeclaredMethod(typeof(Pawn_PathFollower), "StartPath"), nameof(Request));
            Stub(AccessTools.DeclaredMethod(typeof(PathRequest), nameof(PathRequest.Validate)), nameof(Valid));
            var worker = Empty<Pawn>();
            worker.jobs = Empty<Pawn_JobTracker>();
            worker.jobs.curJob = Empty<Job>();
            worker.jobs.curJob.loadID = 33;
            worker.pather = new Pawn_PathFollower(worker);
            var position = AccessTools.Field(typeof(Thing), "positionInt");
            var index = AccessTools.Field(typeof(Thing), "mapIndexOrState");
            position.SetValue(worker, new IntVec3(3, 0, 2));
            var portal = Empty<Building>();
            portal.def = Empty<ThingDef>();
            portal.def.size = new IntVec2(1,1);
            position.SetValue(portal, new IntVec3(1, 0, 2));
            var edge = Activator.CreateInstance(Vif("Connection"));
            AccessTools.Field(edge.GetType(), "departure").SetValue(edge, portal);
            route = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(edge.GetType()));
            route.Add(edge);
            var manager = (GameComponent)Activator.CreateInstance(Vif("InteriorTransitManager"), Current.Game);
            AccessTools.Field(manager.GetType(), "topologyRevision").SetValue(manager, 0);
            var records = (IList)AccessTools.Field(manager.GetType(), "transits").GetValue(manager);

            foreach (sbyte from in new sbyte[] { 1, 0 })
            foreach (bool approaching in new[] { true, false })
            {
                index.SetValue(worker, from);
                index.SetValue(portal, from);
                finder = Empty<PathFinder>();
                var ready = new List<PathRequest>();
                AccessTools.Field(typeof(PathFinder), "workQueue").SetValue(finder, new List<PathRequest>());
                AccessTools.Field(typeof(PathFinder), "tmpCurrentWork").SetValue(finder, ready);
                var record = Activator.CreateInstance(Vif("InteriorTransit"));
                var target = Activator.CreateInstance(Vif("MapTarget"),
                    new LocalTargetInfo(new IntVec3(5, 0, 3)), maps[approaching ? 1-from : from]);
                AccessTools.Field(record.GetType(), "target").SetValue(record, target);
                AccessTools.Field(record.GetType(), "pawn").SetValue(record, worker);
                AccessTools.Field(record.GetType(), "jobId").SetValue(record, 33);
                records.Clear();
                records.Add(record);
                pending = null;
                global.SetValue(Find.TickManager, 15503956);
                manager.GameComponentTick();
                check(pending != null && pending.Target.HasThing == approaching &&
                    records.Count == (approaching ? 1 : 0) && Find.TickManager.TicksGame == 15503956,
                    "transit path issued and world time restored");
                global.SetValue(Find.TickManager, 13023660);
                AccessTools.Method(typeof(PathFinder), "ComputeWorkThisTick").Invoke(finder, null);
                check(ready.Count == 1 && ready[0] == pending && pending.TickStart == 13023660,
                    $"portal queue from map {from}, approaching={approaching}, request {pending.TickStart}, local clock 13023660");
            }
        }
        finally
        {
            foreach (var method in patches) h.Unpatch(method, HarmonyPatchType.Prefix, h.Id);
        }
    }
}
