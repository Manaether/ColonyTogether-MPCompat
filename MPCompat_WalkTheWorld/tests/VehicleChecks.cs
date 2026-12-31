using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using Verse;

internal static class VehicleChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var enter = AccessTools.DeclaredMethod(AccessTools.TypeByName("Vehicles.World.EnterMapUtilityVehicles"), "EnterMap");
        var spawn = AccessTools.DeclaredMethod(enter.DeclaringType,"SpawnCaravanPawns");
        var go = AccessTools.DeclaredMethod(AccessTools.TypeByName("Vehicles.FloatMenuOptionProvider_OrderVehicle"),"GetSingleOption");
        check(new[]{enter,spawn,go}.All(m=>Harmony.GetPatchInfo(m)?.Owners.Contains(Startup.Id)==true),
            "native VF arrival and rejected vehicle orders have host recovery hooks");
        check(PatchProcessor.GetCurrentInstructions(spawn).Count(i=>i.Calls(AccessTools.Method(typeof(VehicleArrival),"Spawn")))==1 &&
            PatchProcessor.GetCurrentInstructions(go).Count(i=>i.Calls(AccessTools.Method(typeof(VehicleArrival),"Lookup")))==1,
            "VF calls exactly one guarded spawn and one guarded single-vehicle lookup");
        RouteRecoveryChecks.Run(check);
        var def = (ThingDef)RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vehicles.VehicleDef"));
        def.size = new IntVec2(2, 4);
        var path = Path.Combine(Environment.GetEnvironmentVariable("RW_WS"),
            "3014906877/1.7/Defs/VehicleDefs/Tier1/Mule/Mule_VehiclePawn.xml");
        if (File.Exists(path))
        {
            var source = XDocument.Load(path).Root.Elements("Vehicles.VehicleDef")
                .Single(x => (string)x.Element("defName") == "VVE_Mule");
            var driver = source.Descendants("li").Single(x => (string)x.Element("key") == "driver");
            check((string)source.Element("size") == "(2,4)" && (int)driver.Element("slotsToOperate") == 1 &&
                source.Descendants("key").Any(k => k.Value == "passenger"), "installed Mule fixture matches size and roles");
        }
        var mule = (Pawn)RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vehicles.VehiclePawn"));
        mule.def = def;
        check(VehicleTravel.Is(mule) && !VehicleTravel.Is(Stubs.NewPawn(4)), "a VF vehicle is not a colonist or ordinary mount");
        var size = new IntVec3(100, 1, 100);
        foreach (Rot4 rot in new[] {Rot4.North,Rot4.East,Rot4.South,Rot4.West})
        {
            var rect = VehicleTravel.Rect(mule, new IntVec3(50,0,50), rot);
            check(rect.Area == 8 && rect.Width == (rot.IsHorizontal ? 4 : 2), "Mule occupies the full rotated 2 by 4 footprint");
            int offset = rect.maxX - 50;
            var touching = VehicleTravel.Rect(mule, new IntVec3(97-offset,0,50),rot);
            var inland = VehicleTravel.Rect(mule, new IntVec3(96-offset,0,50),rot);
            check(Route.TouchesStrip(touching, size) &&
                !Route.TouchesStrip(inland, size), "nose in the outer three cells triggers before the centre");
            check(!VehicleTravel.Fits(rect,size,c=>c.x==rect.maxX && c.z==rect.maxZ) &&
                VehicleTravel.Fits(rect,size,_=>false), "one blocked corner rejects the entire arrival footprint");
            check(!VehicleTravel.Fits(VehicleTravel.Rect(mule, new IntVec3(99,0,99),rot),size,_=>false),
                "a vehicle cannot hang over the destination boundary");
            var request = new IntVec3(50,0,50);
            var actual = VehicleTravel.SpawnPosition(mule,request,rot);
            var expected = rot == Rot4.West ? new IntVec3(49,0,51) :
                rot == Rot4.South ? new IntVec3(49,0,49) : request;
            check(actual == expected,"spawn anchor matches VF for " + rot.AsInt);
            var wipe = GenAdj.OccupiedRect(actual,rot,def.size);
            check(!VehicleTravel.FindLanding(mule,size,rot,new[]{request},
                c=>c==new IntVec3(wipe.minX,0,wipe.minZ),_=>true).IsValid,
                "adjusted spawn cannot clear a blocked cell");
            check(!VehicleTravel.FindLanding(mule,size,rot,new[]{request},_=>false,c=>c!=actual).IsValid,
                "adjusted anchor must be reachable");
            var requested = GenAdj.OccupiedRect(request,rot,def.size);
            check(!VehicleTravel.FindLanding(mule,size,rot,new[]{request},
                c=>c==new IntVec3(requested.maxX,0,requested.maxZ),_=>true).IsValid,
                "blocked VF spawn request cannot initiate automatic relocation");
        }
        check(VehicleTravel.Allowed(1,TravelIntent.Walk) && !VehicleTravel.Allowed(2,TravelIntent.Walk)
            && !VehicleTravel.Allowed(1,TravelIntent.Attack) && !VehicleTravel.Allowed(1,TravelIntent.Trade),
            "vehicle travel never uses the ordinary mixed, raid or trade transfer");
    }
}
