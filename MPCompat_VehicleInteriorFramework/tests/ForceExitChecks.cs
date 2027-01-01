using System.Collections;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

// Continue the approved guest request through the installed VIF job tick,
// leave toil and transition actions. Simulation time, path outcomes, Lord
// memo dispatch and creation of the world object are the test boundaries.
internal static class ForceExitChecks
{
    private static bool path, driverReady;
    private static string memo;
    private static int exits;
    private static Pawn travelling;
    private static bool Receive(TriggerSignal __0) { memo = __0.memo; return false; }
    private static bool Yes(ref bool __result) { __result = true; return false; }
    private static bool Reach(ref bool __result) { __result = path; return false; }
    private static bool Operate(ref bool __result) { __result = driverReady; return false; }
    private static bool Tick(ref int __result) { __result = 600; return false; }
    private static bool Exit(IEnumerable<Pawn> __0, ref object __result)
    {
        travelling = __0.Single();
        exits++;
        __result = RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.World.VehicleCaravan"));
        return false;
    }

    internal static void Run(LordJob_FormAndSendCaravan plan, Pawn mule, Pawn driver, Action<bool,string> check, bool reform)
    {
        var h = new Harmony("isolated.interior.exit");
        void Stub(System.Reflection.MethodInfo method, string prefix) =>
            h.Patch(method, prefix: new HarmonyMethod(typeof(ForceExitChecks),prefix));
        var api = new CaravanBridge.Bindings();
        var type = plan.GetType();
        var def = mule.def;
        var before = Current.Game.tickManager;
        var vehicles = (IList)api.Handlers.GetValue(mule);
        var role = Bridge.Vf("Vehicles.VehicleRoleHandler");
        var handler = RuntimeHelpers.GetUninitializedObject(role);
        var seats = (IList)AccessTools.Field(type,"seats").GetValue(plan);
        var cargo = plan.transferables.Single().AnyThing;
        var initial = cargo.stackCount;
        int target = plan.transferables.Single().CountToTransfer;
        try
        {
            Current.Game.tickManager = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
            Stub(AccessTools.PropertyGetter(typeof(TickManager),"TicksGame"),nameof(Tick));
            Stub(AccessTools.Method(typeof(Lord),"CheckTransitionOnSignal"),nameof(Receive));
            Stub(AccessTools.PropertyGetter(api.Vehicle,"CanMoveFinal"),nameof(Yes));
            Stub(AccessTools.PropertyGetter(role,"RequiredForMovement"),nameof(Yes));
            Stub(AccessTools.PropertyGetter(role,"RoleFulfilled"),nameof(Operate));
            Stub(api.MapRoute,nameof(Reach));
            Stub(AccessTools.Method(Bridge.Vf("Vehicles.CaravanHelper"),"ExitMapAndCreateVehicleCaravan"),nameof(Exit));
            var vehicleDef = (ThingDef)RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehicleDef"));
            vehicleDef.defName = def.defName;
            vehicleDef.category = ThingCategory.Pawn;
            vehicleDef.race = def.race;
            vehicleDef.size = new IntVec2(2,4);
            mule.def = vehicleDef;
            AccessTools.Field(role,"vehicle").SetValue(handler,mule);
            vehicles.Add(handler);
            seats.Add(api.SeatConstructor.Invoke(new object[]{driver,handler}));
            AccessTools.Field(type,"exit").SetValue(plan,mule.Position);
            var graph = plan.CreateGraph();
            var leave = graph.lordToils[1];
            leave.lord = plan.lord;
            void Transition(int index)
            {
                var stage = graph.transitions[index];
                foreach (var action in stage.preActions) action.DoAction(stage);
                memo = null;
            }
            exits = 0;
            memo = null;
            path = driverReady = false;
            check(AccessTools.Method(type,"NextHaul").Invoke(plan,new object[]{driver})==null &&
                (int)AccessTools.Field(type,"lastSourceRefresh").GetValue(plan)==600,
                "forced solo driver skips source refresh and item planning");
            plan.LordJobTick();
            check(memo==null && exits==0,"a seated pawn who cannot operate the required role still blocks departure");
            driverReady = true;
            cargo.stackCount = 16;
            plan.LordJobTick();
            check(memo==null && exits==0,"a real overload acquired after force approval still blocks departure");
            cargo.stackCount = initial;
            plan.LordJobTick();
            check(memo=="VIF_Packed" && cargo.stackCount==initial, "native packing advances with actual cargo " + initial);
            Transition(0);
            if (!reform)
            {
                leave.LordToilTick();
                check(memo==null && exits==0,"force cannot pass a blocked exit");
                path = true;
            }
            leave.LordToilTick();
            check(memo=="ReadyToExitMap","VIF requests departure when the exit becomes reachable");
            Transition(1);
            plan.LordJobTick();
            check(exits==1 && travelling==mule && ((IEnumerable<Pawn>)api.Aboard.GetValue(mule)).Single()==driver &&
                Payload.Contents(mule).Single()==cargo && cargo.stackCount==initial &&
                plan.transferables.Single().CountToTransfer==target && memo==null,
                $"one world handoff with Mule, driver and {initial}/{target} unchanged on reform={reform}");
            check(CaravanBridge.ForceOnHost(mule.Map.uniqueID,plan.lord.loadID,mule.thingIDNumber)==-10,
                "a completed packing plan cannot be forced twice");
        }
        finally
        {
            h.UnpatchAll(h.Id);
            seats.Clear();
            vehicles.Clear();
            cargo.stackCount = initial;
            mule.def = def;
            Current.Game.tickManager = before;
            travelling = null;
        }
    }
}
