using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using Verse;

internal static class UnloadChecks
{
    private sealed class Stack : Thing
    {
        internal Map Registered, Blocked;
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            if (map != null && map == Blocked) throw new InvalidOperationException("blocked");
            Registered = map;
        }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish) => Registered = null;
        public override Thing SplitOff(int count)
        {
            stackCount -= count;
            return new Stack { stackCount = count, def = def, Blocked = Blocked };
        }
        public override bool TryAbsorbStack(Thing other, bool respectStackLimit)
        {
            stackCount += other.stackCount;
            other.stackCount = 0;
            return true;
        }
    }

    private static bool SimulateShelf(ref CargoBox __result)
    {
        __result = (CargoBox)RuntimeHelpers.GetUninitializedObject(typeof(CargoBox));
        return false;
    }

    internal static void Run(Harmony sandbox, Action<bool,string> check)
    {
        var resolve = AccessTools.Method(typeof(CargoStorageTab), nameof(CargoStorageTab.Shelf));
        sandbox.Patch(resolve, prefix: new HarmonyMethod(typeof(UnloadChecks), nameof(SimulateShelf)));
        try
        {
            var mule = (Pawn)RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn"));
            mule.def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
            var tabs = mule.GetInspectTabs().ToArray();
            check(tabs.OfType<CargoContentsTab>().Count()==1 && tabs.OfType<CargoStorageTab>().Count()==1,
                "vehicle has a Contents tab alongside Storage");
        }
        finally { sandbox.Unpatch(resolve, HarmonyPatchType.Prefix, sandbox.Id); }
        bool Valid(params int[] wire) => CargoUnload.ValidRequest(wire);
        check(Valid(42,75,25) && Valid(42,75,75,43,22,22), "partial stack and bulk unloading");
        check(!Valid() && !Valid(42,75) && !Valid(42,75,0) && !Valid(42,75,76) && !Valid(-1,75,1)
            && !Valid(42,75,20,42,75,35) && !Valid(new int[9000]), "invalid and duplicate unload requests rejected");
        check(CargoUnload.UnloadCargo(1,2,3,4,new[]{42,75,75}) < 0, "offline unload rejected");
        var steel = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        steel.category = ThingCategory.Item;
        steel.stackLimit = 75;
        var stack = new Stack { def=steel, thingIDNumber=42, stackCount=75 };
        var reserved = new Stack { def=steel, thingIDNumber=43, stackCount=22 };
        var goods = new Dictionary<int, Thing> { [42]=stack, [43]=reserved };
        var outside = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        var cell = new IntVec3(10,0,45);
        Stack result = null;
        bool Move(Thing t, int count) => (result = (Stack)CargoUnload.MoveOutside(t,count,outside,cell)) != null;
        int Try(params int[] wire) => CargoUnload.DropRows(wire,goods, t => t != reserved,Move);
        check(Try(42,75,25,43,22,22)==1 && result.Registered==outside && result.Position==cell &&
            result.stackCount==25 && stack.stackCount==50 && reserved.stackCount==22, "partial unload preserves counts and skips locked stacks");
        check(Try(42,75,25)==0 && Try(44,1,1)==0 && stack.stackCount==50, "stale and missing stacks cannot be unloaded twice");
        check(CargoUnload.DropRows(new[]{42,50,50},goods,_=>true,(_,_)=>false)==0 && stack.stackCount==50,
            "no exterior space leaves cargo aboard");
        stack.Blocked=outside;
        try { Try(42,50,20); throw new Exception("missing placement failure"); }
        catch (InvalidOperationException) { check(stack.stackCount==50, "failed partial unload restores split"); }
        stack.Blocked=null;
        check(Try(42,50,50)==1 && result==stack && stack.Registered==outside && stack.stackCount==50,
            "whole unload moves the original stack outside");
        var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        pawn.def = steel;
        pawn.stackCount = 1;
        check(!CargoBox.Eligible(pawn),
            "passengers cannot be dropped as cargo");
    }
}
