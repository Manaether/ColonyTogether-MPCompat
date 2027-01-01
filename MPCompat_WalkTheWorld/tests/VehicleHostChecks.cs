using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using RimWorld;
using RimWorld.Planet;
using Verse;

// Real host handler, VF types, handler links, footprint and transfer code. Replace game-only
// pathing, world registration, spawning and destruction with effects on disposable objects.
internal static class VehicleHostChecks
{
    private static Pawn mule, driver, passenger;
    private static Caravan caravan;
    private static bool transit, passable, blocked, engine, noRoutes;
    private static int exits, entries, destroyed;
    private static readonly List<Thing> cargo = new();
    private static readonly IntVec3 originSize = new(100,1,100), targetSize = new(60,1,60);
    private static IntVec3 start = new(96,0,50);
    private static Rot4 heading;
    private static Type VF(string name) => AccessTools.TypeByName("Vehicles." + name);
    private static object Blank(string name) => RuntimeHelpers.GetUninitializedObject(VF(name));
    private static void Set(object obj,string field,object value) =>
        AccessTools.Field(obj.GetType(),field).SetValue(obj,value);

    internal static bool Spawned(object thing) => mule == null ||
        (thing != driver && thing != passenger && (thing != mule || !transit));
    internal static List<Thing> Contents(IThingHolder holder) =>
        mule != null && holder == mule ? new(cargo) : new();

    private static Pawn Board(int id)
    {
        var pawn = Stubs.NewPawn(id);
        var handler = (IThingHolder)Blank("VehicleRoleHandler");
        Set(handler,"vehicle",mule);
        var seat = new ThingOwner<Pawn>(handler);
        seat.InnerListForReading.Add(pawn);
        Set(handler,"thingOwner",seat);
        Set(pawn,"holdingOwner",seat);
        return pawn;
    }

    internal static void Run(Action<bool,string> check,Map origin, bool objective = false)
    {
        var h = new Harmony("isolated.wtw.vehicle");
        void Stub(MethodInfo method,string name) => h.Patch(method, prefix: new HarmonyMethod(typeof(VehicleHostChecks),name));
        var previous = Stubs.Here;
        try
        {
            Stubs.Here = origin;
            mule = (Pawn)Blank("VehiclePawn");
            mule.thingIDNumber = 66;
            mule.def = (ThingDef)Blank("VehicleDef");
            mule.def.size = new IntVec2(2,4);
            mule.def.rotatable = true;
            var type = AccessTools.Field(mule.def.GetType(),"type");
            type.SetValue(mule.def,Enum.Parse(type.FieldType,"Land"));
            Set(mule.def,"canCaravan",true);
            var ignition = Blank("VehicleIgnitionController");
            Set(ignition,"drafted",true);
            Set(mule,"ignition",ignition);
            Set(mule,"positionInt",start);
            driver = Board(22);
            passenger = Board(23);
            var aboard = new List<Pawn> {driver,passenger};
            Set(mule,"<AllPawnsAboard>k__BackingField",aboard);
            var item = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
            cargo.AddRange(new Thing[] {driver,passenger,item});
            Stubs.Pawns.Add(mule);
            if (!objective) NativeRouteChecks.Run(check,mule);
            Stub(AccessTools.DeclaredPropertyGetter(mule.GetType(),"CanMoveFinal"),nameof(Engine));
            Stub(AccessTools.DeclaredPropertyGetter(mule.GetType(),"CompFueledTravel"),nameof(NoFuelComp));
            Stub(AccessTools.Method(typeof(VehicleTravel),"Passable"),nameof(Passable));
            Stub(AccessTools.Method(typeof(VehicleTravel),"Landing"),nameof(Landing));
            Stub(AccessTools.PropertyGetter(typeof(WorldObject),"Spawned"),nameof(OnWorld));
            Stub(AccessTools.Method(VF("CaravanHelper"),"ExitMapAndCreateVehicleCaravan"),nameof(Exit));
            Stub(AccessTools.Method(typeof(GenSpawn),"Spawn",new[]{typeof(Thing),typeof(IntVec3),typeof(Map),
                typeof(Rot4),typeof(WipeMode),typeof(bool),typeof(bool)}),nameof(Spawn));
            Stub(AccessTools.DeclaredMethod(VF("World.VehicleCaravan"),"Destroy"),nameof(Destroy));
            int Go() => Startup.Travel(origin,48,new[]{66});
            passable = true;
            if (objective)
            {
                exits = entries = destroyed = 0;
                engine = true;
                var previousSeat = driver.ParentHolder;
                int Visit() => Startup.Travel(origin,48,new[]{66},(int)TravelIntent.VisitSite,122,-1);
                Stubs.Foreign=true;
                check(Visit()==-2 && exits==0,"objective excludes a foreign driver");
                Stubs.Foreign=false;
                check(Visit()==94 && exits==1 && Stubs.Here==Stubs.Battle && driver.ParentHolder==previousSeat &&
                    cargo.Any(t=>ReferenceEquals(t,item)) && aboard.Contains(passenger),"Mule and its crew take one native objective arrival");
                return;
            }
            check(VehicleTravel.Driving(mule), "drafted land vehicle recognized");
            check(Startup.Travel(origin,48,new[]{11,66})==-21,"no mixed foot and vehicle departure");
            check(Go()==-22,"missing movement capability prevents exit");
            engine = true;
            Stub(AccessTools.Method(typeof(VehicleTravel),"Capture"),nameof(AllowCapture));
            MPCompat_VehicleInteriorFramework.Payload.Overweight = true;
            check(Go()==-26 && exits==0,"overweight cabin has a specific refusal when the interior vetoes capture");
            MPCompat_VehicleInteriorFramework.Payload.Overweight = false;
            Stubs.Foreign = true;
            check(Go()==-2,"a foreign driver cannot be moved through the Mule");
            Stubs.Foreign = false;
            cargo.Add(Stubs.NewPawn(27));
            check(Go()==-22,"unlisted passenger in cargo refuses exit");
            cargo.RemoveAt(cargo.Count-1);
            passable = false;
            check(Go()==-27 && exits==0,"impassable terrain is distinct from a crew or cargo failure");
            passable = true;
            Stubs.OnRecheck = () => aboard.Remove(driver);
            check(Go()==-22,"changed crew at host recheck refuses exit");
            aboard.Add(driver);
            noRoutes = true;
            check(Go()==-25 && exits==0 && Stubs.Here==origin,"missing destination routes keep the Mule at origin");
            noRoutes = false;
            blocked = true;
            check(Go()==-23 && exits==0 && Stubs.Here==origin,"blocked footprint leaves crew at origin");
            blocked = false;
            var seat = driver.ParentHolder;
            foreach (var direction in new[]{Rot4.East,Rot4.South,Rot4.West,Rot4.North})
            {
                Stubs.Here = origin;
                exits = entries = destroyed = 0;
                heading = direction;
                start = new IntVec3(50,0,50) + direction.FacingCell * 47;
                Set(mule,"positionInt",start);
                check(Go()==77 && exits==1 && entries==1 && destroyed==1,
                    "one vehicle exits and arrives on confirmed map heading " + direction.AsInt);
                check(driver.ParentHolder==seat && aboard.Contains(passenger) && cargo.Any(t=>ReferenceEquals(t,item)) &&
                    !Route.TouchesStrip(VehicleTravel.Rect(mule,mule.Position,direction),targetSize),
                    "driver, passenger and cargo stay attached outside the return strip");
                check(Go()==-1 && exits==1,"stale request cannot repeat vehicle transfer");
            }
        }
        finally
        {
            h.UnpatchAll(h.Id);
            Stubs.Pawns.Remove(mule);
            Stubs.Here = previous;
            Stubs.Foreign = false;
            Stubs.OnRecheck = null;
            mule = driver = passenger = null;
            cargo.Clear();
        }
    }

    internal static void Arrive(Caravan value)
    {
        if (value != caravan || !transit) throw new Exception("wrong vehicle caravan");
        caravan.pawns.InnerListForReading.Remove(mule);
        transit=false;
    }

    private static bool Engine(ref bool __result){__result=engine;return false;}
    private static bool AllowCapture(Pawn __0) => MPCompat_VehicleInteriorFramework.Payload.CanDepart(__0);
    private static bool NoFuelComp()=>false;
    private static bool Passable(ref bool __result){__result=passable;return false;}
    private static bool OnWorld(ref bool __result){__result=destroyed==0;return false;}
    private static bool Landing(ref Rot4 __2, ref bool __3, ref IntVec3 __result)
    {
        var border = Route.Arrival(start,originSize,targetSize,out __2);
        __3 = !noRoutes;
        // Leave the projected entry obstructed during every successful host test.
        __result = noRoutes ? IntVec3.Invalid :
            VehicleTravel.SearchLanding(mule,targetSize,border,__2,
                c=>blocked || c.DistanceToSquared(border)<=14*14,_=>true,false);
        return false;
    }
    private static bool Exit(IEnumerable<Pawn> __0,Faction __1,PlanetTile __2,PlanetTile __3,PlanetTile __4,
        bool __5,ref object __result)
    {
        if (__0.Single()!=mule || __2!=__3 || __4.Valid || __5) throw new Exception("unexpected exit");
        caravan = (Caravan)Blank("World.VehicleCaravan");
        caravan.ID=82;
        Set(caravan,"tile",__2);
        caravan.pather=(Caravan_PathFollower)RuntimeHelpers.GetUninitializedObject(typeof(Caravan_PathFollower));
        var root = new ThingOwner<Pawn>(caravan);
        root.InnerListForReading.Add(mule);
        Set(caravan,"pawns",root);
        Set(caravan,"factionInt",__1);
        transit = true;
        exits++;
        __result=caravan;
        return false;
    }
    private static bool Spawn(Thing __0,IntVec3 __1,Map __2,Rot4 __3,ref Thing __result)
    {
        if (!transit || __0!=mule || __3!=heading || __2.uniqueID!=77) throw new Exception("wrong spawn");
        caravan.pawns.InnerListForReading.Remove(mule);
        Set(mule,"positionInt",VehicleTravel.SpawnPosition(mule,__1,__3));
        Stubs.Here=__2;
        transit=false;
        entries++;
        __result=mule;
        return false;
    }
    private static bool Destroy()
    {
        if (caravan.pawns.Count!=0 || transit) throw new Exception("premature caravan removal");
        destroyed++;
        return false;
    }
}
