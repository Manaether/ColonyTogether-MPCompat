using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using Verse;
using Verse.AI;

internal static class ForceHaulChecks
{
    private static Map map;
    private static int ended;
    private static bool skip;
    private static bool MapOf(ref Map __result) { __result = map; return false; }
    private static bool OnMap(ref bool __result) { __result = true; return false; }
    private static bool SkipTick() => false;
    private static bool Tick(ref int __result) { __result = 120; return false; }
    private static bool Finish(Pawn_JobTracker __instance, JobCondition __0, bool __1)
    {
        if (__0 != JobCondition.InterruptForced || __1) throw new Exception("force must not schedule another hauling job");
        ended++;
        __instance.curJob = null;
        return false;
    }
    private static bool Drop(Pawn_CarryTracker __instance, ref bool __result)
    {
        if (!skip) __instance.innerContainer.InnerListForReading.Clear();
        __result = !skip;
        return false;
    }
    private static bool Authorized(ref bool __result) { __result = true; return false; }
    private static bool Remove(Pawn_JobTracker __instance, Job __0, bool __2)
    {
        if (__2) throw new Exception("force started a queued job");
        __instance.jobQueue.Extract(__0);
        return false;
    }
    internal static void Run(LordJob_FormAndSendCaravan plan, Pawn mule, Pawn driver, Map origin, Thing item,
        Action<bool,string> check)
    {
        var h = new Harmony("isolated.interior.hauls");
        void Stub(System.Reflection.MethodInfo method, string name, int order=Priority.First) =>
            h.Patch(method, prefix: new HarmonyMethod(typeof(ForceHaulChecks), name) { priority = order });
        var lord = plan.lord;
        var worker = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        worker.thingIDNumber = 444;
        worker.def = driver.def;
        worker.lord = lord;
        worker.jobs = (Pawn_JobTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_JobTracker));
        worker.carryTracker = new Pawn_CarryTracker(worker);
        var faction = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
        faction.def = new FactionDef { isPlayer = true };
        var owner = AccessTools.Field(typeof(Thing),"factionInt");
        var old = mule.Faction;
        owner.SetValue(mule, faction);
        owner.SetValue(worker, faction);
        lord.faction = faction;
        lord.ownedPawns.Add(worker);
        var type = plan.GetType();
        map = origin;
        map.info = new MapInfo();
        map.components = new();
        ended = 0;
        var hauling = new JobDef { defName="VIF_CaravanHaul" };
        Job Order(Thing target) => new Job { def=hauling, lord=lord, targetC=target };
        var manager = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
        var game = Current.Game;
        try
        {
            Current.Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            Current.Game.tickManager = manager;
            AccessTools.Field(typeof(Game),"components").SetValue(Current.Game,new List<GameComponent>());
            Stub(AccessTools.PropertyGetter(typeof(TickManager),"TicksGame"), nameof(Tick));
            Stub(AccessTools.PropertyGetter(typeof(Thing),"Map"), nameof(MapOf));
            Stub(AccessTools.PropertyGetter(typeof(Thing),"Spawned"), nameof(OnMap), Priority.First+1);
            Stub(AccessTools.DeclaredMethod(type,"LordJobTick"), nameof(SkipTick), Priority.Last);
            Stub(AccessTools.Method(typeof(Pawn_JobTracker),"EndCurrentJob"), nameof(Finish));
            Stub(AccessTools.Method(typeof(Pawn_JobTracker),"EndCurrentOrQueuedJob"), nameof(Remove));
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Pawn_CarryTracker)).Where(m=>m.Name=="TryDropCarriedThing"))
                Stub(m, nameof(Drop), Priority.First+1);
            Stub(AccessTools.Method(typeof(CaravanBridge),"HaulSourceAllowed"), nameof(Authorized));
            void Step() => plan.LordJobTick();
            var hasHauls = AccessTools.Method(type,"HasPackingJob");
            worker.jobs.curJob = Order(item);
            worker.jobs.jobQueue = new JobQueue();
            var rescue = Order(driver);
            var other = new Job { def=new JobDef {defName="OtherTask"} };
            worker.jobs.jobQueue.EnqueueLast(rescue);
            worker.jobs.jobQueue.EnqueueLast(Order(item));
            worker.jobs.jobQueue.EnqueueLast(other);
            check(hasHauls.Invoke(plan,null) is true, "a live item haul still blocks native boarding after cargo approval");
            Step();
            check(ended==1 && hasHauls.Invoke(plan,null) is false, "force interrupts an uncollected order instead of waiting forever");
            check(worker.jobs.jobQueue.Count==2 && worker.jobs.jobQueue[0].job==rescue &&
                worker.jobs.jobQueue[1].job==other, "force selectively removes queued item pickups while preserving rescue and unrelated jobs");
            var portal = new Job { def = new JobDef { defName="VIF_InteriorTravel" } };
            var ctx = Bridge.Vif("VehicleInteriorFramework.ConnectedMaps.JobMapContext");
            var context = AccessTools.Method(ctx,"For").Invoke(null, new object[]{portal});
            var continuation = AccessTools.Field(ctx,"continuation");
            continuation.SetValue(context, Order(item));
            worker.jobs.curJob = portal;
            Step();
            check(ended==2 && worker.CurJob==null, "force ends the outer portal job for pending item pickups");
            continuation.SetValue(context,Order(driver));
            worker.jobs.curJob = portal;
            Step();
            check(ended==2 && worker.CurJob==portal, "force preserves passenger hauling across a portal");
            worker.jobs.curJob = Order(item);
            worker.jobs.curJob.lord = null;
            Step();
            check(ended==2, "force ignores a haul outside its own plan");
            worker.jobs.curJob = Order(item);
            var held = new Thing { def=item.def, stackCount=3, thingIDNumber=402 };
            worker.carryTracker.innerContainer.InnerListForReading.Add(held);
            skip = true;
            Step();
            check(ended==2 && worker.carryTracker.CarriedThing==held, "failed safe drop preserves both the stack and the job");
            skip = false;
            Step();
            Step();
            check(ended==3 && worker.carryTracker.CarriedThing==null && held.stackCount==3,
                "after a safe drop the haul ends once without changing the stack");
        }
        finally
        {
            h.UnpatchAll(h.Id);
            lord.ownedPawns.Remove(worker);
            lord.faction = null;
            owner.SetValue(mule,old);
            Current.Game = game;
            map = null;
        }
    }
}
