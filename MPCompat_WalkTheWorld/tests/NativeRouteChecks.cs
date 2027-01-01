using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class NativeRouteChecks
{
    private static Type VF(string name) => AccessTools.TypeByName("Vehicles."+name);
    private static object Blank(string name) => RuntimeHelpers.GetUninitializedObject(VF(name));
    private static void Set(object obj,string field,object value) =>
        AccessTools.Field(obj.GetType(),field).SetValue(obj,value);
    private static void Prop(object obj,string name,object value) => Set(obj,"<"+name+">k__BackingField",value);
    private static int builds, clears, queries, spawns, recalculations;
    private static Array emptyCells;
    private static object restoredRegion;
    private static bool Recalculate(){recalculations++;return false;}
    private static bool open;
    private static IntVec3 placed, requested;
    private static readonly IntVec3 inland=new(10,0,12), pocket=new(4,0,12);
    private static bool Clear(){clears++;return false;}
    private static bool Build()
    {
        builds++;
        if (emptyCells!=null && restoredRegion!=null && recalculations>0)
            emptyCells.SetValue(restoredRegion,inland.z*30+inland.x);
        return false;
    }
    private static bool Skip()=>false;
    private static bool Query(IntVec3 __1, ref IntVec3 __2, ref bool __result)
    {
        queries++;
        __result=open && builds>0;
        __2=__result?__1:IntVec3.Invalid;
        return false;
    }
    private static bool Alternative(IntVec3 __2,Func<IntVec3,bool> __4,ref IntVec3 __result)
    {
        __result=__4(__2)?__2:open?inland:IntVec3.Invalid;
        return false;
    }
    private static bool Place(Thing __0,IntVec3 __1,ref Thing __result)
    {
        spawns++;placed=__1;__result=__0;return false;
    }
    private static bool Enter(Caravan __0,Map __1)
    {
        AccessTools.Method(typeof(VehicleArrival),"Spawn").Invoke(null,
            new object[]{__0.pawns[0],requested,__1,Rot4.East,WipeMode.Vanish,false,false});
        return false;
    }

    private static Map Fixture(Pawn pawn,bool empty=false)
    {
        var map=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        map.info=new MapInfo();
        AccessTools.GetDeclaredFields(typeof(MapInfo)).First(f=>f.FieldType==typeof(IntVec3)).SetValue(map.info,new IntVec3(30,1,30));
        var system=(MapComponent)Blank("VehiclePathingSystem");
        Set(map,"components",new List<MapComponent>{system});
        var container=Blank("PathDataContainer");
        Prop(system,"PathData",container);
        var data=Blank("PathData");
        Prop(data,"VehiclePathGrid",Blank("VehiclePathGrid"));
        var array=Array.CreateInstance(data.GetType(),1);
        array.SetValue(data,0);
        Set(container,"pathDatas",array);
        var regions=Blank("RegionData");
        Prop(data,"RegionData",regions);
        var updater=Blank("VehicleRegionAndRoomUpdater");
        Set(regions,"regionAndRoomUpdater",updater);
        Prop(updater,"Enabled",true);
        Set(updater,"createdFor",pawn.def);
        Set(regions,"reachability",Blank("VehicleReachability"));
        var manager=Blank("VehicleRegionGridManager");
        Set(regions,"regionGridManager",manager);
        var grid=Blank("VehicleRegionGrid");
        Set(manager,"normal",grid);
        var cells=Array.CreateInstance(VF("VehicleRegion"),900);
        Set(grid,"regionGrid",cells);
        var region=Blank("VehicleRegion");
        Set(region,"valid",true);
        Prop(region,"Room",Blank("VehicleRoom"));
        for(int z=6;z<24;z++)for(int x=9;x<21;x++) cells.SetValue(region,z*30+x);
        if(empty)
        {
            emptyCells=cells;
            Array.Clear(cells);
            restoredRegion=region;
        }
        return map;
    }

    internal static void Run(Action<bool,string> check,Pawn pawn)
    {
        var h=new Harmony("isolated.wtw.nativeVf");
        var old=Stubs.Here;
        void Stub(MethodInfo method,string name) =>
            h.Patch(method,prefix:new HarmonyMethod(typeof(NativeRouteChecks),name){priority=Priority.Last});
        try
        {
            Stub(AccessTools.PropertyGetter(VF("Config.FeatureFlags"),"RaidersEnabled"),nameof(Skip));
            Stub(AccessTools.Method(typeof(VehicleTravel),"Initialize"),nameof(Skip));
            Stub(AccessTools.Method(VF("VehicleRegionAndRoomUpdater"),"RebuildAllVehicleRegions"),nameof(Build));
            Stub(AccessTools.Method(VF("VehicleRegionAndRoomUpdater"),"TryRebuildVehicleRegions"),nameof(Skip));
            Stub(AccessTools.Method(VF("VehiclePathGrid"),"RecalculateAllPerceivedPathCosts"),nameof(Recalculate));
            Stub(AccessTools.Method(VF("VehicleReachability"),"ClearCache",Type.EmptyTypes),nameof(Clear));
            Stub(AccessTools.Method(VF("PathingHelper"),"TryFindNearestStandableCell"),nameof(Query));
            Stub(AccessTools.Method(typeof(VehicleTravel),"ClearLanding"),nameof(Alternative));
            Stub(AccessTools.Method(typeof(GenSpawn),"Spawn",new[]{typeof(Thing),typeof(IntVec3),typeof(Map),
                typeof(Rot4),typeof(WipeMode),typeof(bool),typeof(bool)}),nameof(Place));
            h.Patch(AccessTools.PropertyGetter(typeof(Map),"ParentFaction"),prefix:new HarmonyMethod(typeof(Stubs),"PlayerFaction"));
            var enter=AccessTools.DeclaredMethod(VF("World.EnterMapUtilityVehicles"),"EnterMap");
            Stub(enter,nameof(Enter));
            var map=Stubs.Here=Fixture(pawn);
            check(map.Size.x==30 && VehicleRoutes.Prepare(pawn,map,true,out var routes) &&
                routes(inland) && !routes(pocket) && builds==1 && clears==1,
                "real VF path and region types resolve a live inland room and invalidate the cache once");

            check(recalculations==1, "refresh reused path costs even when a live inland room still exists");
            check(VehicleRoutes.Prepare(pawn,map,true,out var cached) && cached(inland) && recalculations==1 &&
                builds==1, "repeated arrivals sharing a grid respect its cost refresh cooldown");
            var caravan=(Caravan)Blank("World.VehicleCaravan");
            var roots=new ThingOwner<Pawn>(caravan);
            roots.InnerListForReading.Add(pawn);
            Set(caravan,"pawns",roots);
            Set(caravan,"factionInt",pawn.Faction);
            void Arrive(CaravanEnterMode mode)
            {
                var args=Activator.CreateInstance(VF("World.EnterMapUtilityVehicles+SpawnParams"),mode);
                enter.Invoke(null,new object[]{caravan,Stubs.Here=Fixture(pawn),args});
            }
            open=true;
            requested=pocket;
            Arrive(CaravanEnterMode.Edge);
            check(placed==inland && spawns==1 && builds==2,"native edge spawn uses one connected replacement");
            open=false;
            Arrive(CaravanEnterMode.Edge);
            check(placed==pocket && spawns==2,"no safe replacement preserves VF's single native spawn");
            Arrive(CaravanEnterMode.Center);
            check(placed==pocket && spawns==3 && builds==3,"centre spawns are untouched");
            Stubs.Host=false;
            Arrive(CaravanEnterMode.Edge);
            check(placed==pocket && spawns==4 && builds==3,"guest does not rebuild or relocate");
            builds=clears=recalculations=0;
            bool Lookup() => VehicleArrival.Lookup(pawn,inland,out var cell,-1) && cell==inland;
            check(!Lookup() && queries==1 && builds==0,"client refusal cannot rebuild host routes");
            Stubs.Host=true;
            open=true;
            check(Lookup() && queries==3 && builds==1 && clears==1 && recalculations==1,
                "one host refresh recovers stale VF costs and regions");
            check(Lookup() && queries==4 && builds==1,"successful order never refreshes");
            open=false;
            check(!Lookup() && queries==5 && builds==1,"repeated blocked orders respect cooldown");
            Stubs.Here=Fixture(pawn);
            check(!Lookup() && queries==7 && builds==2 && clears==2,"a genuinely unreachable cell stays refused after refresh");
            open=false;
            Stubs.Here=map;
            check(!Lookup() && builds==3 && recalculations==3,
                "an immediate failed move after arrival gets one deeper cost refresh");
            check(!Lookup() && builds==3 && recalculations==3,"arrival retry cannot cause a rebuild loop");
            requested=new IntVec3(14,0,14);
            open=true;
            Arrive(CaravanEnterMode.Edge);
            check(placed==requested && spawns==5,"connected normal arrival keeps its original location");
            requested=pocket;
            Stubs.Session=false;
            Arrive(CaravanEnterMode.Edge);
            check(placed==pocket && spawns==6 && builds==4,"single player keeps native handling");
            Stubs.Session=true;
            var stale=Fixture(pawn);
            var sys=stale.components.Single();
            Prop(sys,"PathGridDebouncer",Blank("GridDebouncer"));
            string reason=null;
            check(!VehicleRoutes.Prepare(pawn,stale,true,out _,s=>reason=s) && reason=="grid capture" && builds==4,
                "grid capture in progress prevents a conflicting refresh");
            builds=recalculations=0;
            var fresh=Fixture(pawn,true);
            check(VehicleRoutes.Prepare(pawn,fresh,true,out var retry) && retry(inland) &&
                recalculations==1 && builds==1,"an empty cached route grid recovers in one pass before departure");
            var closed=Fixture(pawn,true);
            restoredRegion=null;
            builds=recalculations=0;
            check(!VehicleRoutes.Prepare(pawn,closed,true,out _) && recalculations==1 && builds==1,
                "a still empty grid cannot authorize an exit");
            emptyCells=null;
        }
        finally
        {
            Stubs.Host=true;
            Stubs.Session=true;
            Stubs.Here=old;
            h.UnpatchAll(h.Id);
        }
    }
}
