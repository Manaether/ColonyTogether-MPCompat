using HarmonyLib;
using MPCompat_WalkTheWorld;
using Verse;

internal static class RouteRecoveryChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var grid = new object[30*30];
        var pocket = new object();
        var main = new object();
        var stale = new object();
        for (int i=0;i<grid.Length;i++) grid[i]=stale;
        for (int z=7;z<20;z++)
            for (int x=9;x<20;x++) grid[z*30+x]=main;
        grid[12*30+4]=pocket;
        var size = new IntVec3(30,1,30);
        var route = VehicleRoutes.Connected(size, grid, r=>r==stale?null:r);
        var near = new IntVec3(4,0,12);
        var inland = new IntVec3(9,0,12);
        check(!route(near) && route(inland) && !route(IntVec3.Invalid),
            "ignore stale grid entries and isolated edge pocket, use main VF room");
        var def = (ThingDef)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vehicles.VehicleDef"));
        def.size = new IntVec2(2,4);
        var pawn = (Pawn)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vehicles.VehiclePawn"));
        pawn.def=def;
        check(VehicleTravel.FindLanding(pawn,size,Rot4.East,new[]{near,inland},_=>false,route)==inland,
            "Walk the World skips a clear cell in a disconnected vehicle room");
        check(!VehicleTravel.FindLanding(pawn,size,Rot4.East,new[]{near},_=>false,route).IsValid,
            "Walk the World does not exit if only the isolated pocket is clear");
        check(!VehicleRoutes.Connected(size,new object[900],r=>r)(inland),"missing VF grid cannot authorize an exit");
        var garage = new object();
        for (int z=7;z<20;z++) for (int x=4;x<9;x++) grid[z*30+x]=garage;
        var homeRoute=VehicleRoutes.Connected(size,grid,r=>r==stale?null:r,
            c=>c.x==8 && c.z==12);
        check(homeRoute(near) && !homeRoute(inland),"a smaller region reaching home wins over a larger isolated field");
        var both=VehicleRoutes.Connected(size,grid,r=>r==stale?null:r,
            c=>c.z==12 && c.x>=8);
        check(both(near) && both(inland),"two valid approaches to the base both remain usable");
        var cooldown = new VehicleRoutes.RefreshWindow();
        check(cooldown.Claim(1000) && !cooldown.Claim(1001) && cooldown.Claim(61000),
            "shared grid rebuild is throttled and becomes eligible again");
        int attempts=0;
        var worker=new Worker();
        var ok=VehicleRoutes.Exclusive(worker,()=>{attempts++;return worker.State=="Suspended";});
        check(ok && attempts==1 && worker.State=="Running","drain and restore only the active VF worker");
        worker.State="Suspended";
        check(VehicleRoutes.Exclusive(worker,()=>true) && worker.State=="Suspended" && worker.resumes==1,
            "pre-existing suspension is preserved");
        worker.State="Stopping";
        check(!VehicleRoutes.Exclusive(worker,()=>{attempts++;return true;}) && attempts==1,
            "skip a worker that is shutting down");
        worker.State="Running";
        try { VehicleRoutes.Exclusive(worker,()=>throw new InvalidOperationException()); }
        catch(InvalidOperationException) {}
        check(worker.State=="Running" && worker.resumes==2,"restore worker on failed rebuild");
    }

    private sealed class Worker
    {
        public int resumes;
        public string State {get;set;}="Running";
        public void Suspend()=>State="Suspended";
        public void Unsuspend(){resumes++;State="Running";}
    }
}
