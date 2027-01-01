using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

var root=Environment.GetEnvironmentVariable("RW_GAME");
AssemblyLoadContext.Default.Resolving += (ctx,n)=> File.Exists(Path.Combine(root,n.Name+".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(root,n.Name+".dll")) : null;
int checks=0;
void Check(bool ok,string name)
{
    if(!ok) throw new Exception(name);
    Console.WriteLine("OK "+name);checks++;
}
if (args.Contains("--ct"))
{
    var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
    var ct = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
    var api = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"));
    Check(ct.GetType("ColonyTogether.SessionRuntime") != null && api.GetType("RimworldMultiplayer.Api.Multiplayer") != null,
        "ColonyTogether and API v12 assemblies loaded for the offline probe");
}
if (args.Contains("--seats")) SeatProbe.Run(Check);

var h=new Harmony("isolated.caravan");
void Patch(MethodBase m,string stub)=>h.Patch(m,prefix:new HarmonyMethod(typeof(Fake),stub));
Patch(AccessTools.PropertyGetter(typeof(Thing),"MarketValue"),nameof(Fake.Value));
Patch(AccessTools.Method(typeof(WorldPathing),"FindPath"),nameof(Fake.Path));
var rows=Enumerable.Range(1,512).Select(i=>{
    var row=new TransferableOneWay();
    var thing=(Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
    thing.thingIDNumber=i;
    row.things.Add(thing);
    return row;
}).ToArray();
var comparer=new TransferableComparer_MarketValue();
int[] Sort()=>rows.OrderBy(r=>r,comparer).Select(r=>r.AnyThing.thingIDNumber).ToArray();
var expected=Sort();int before=Fake.Values;
Console.WriteLine($"Vanilla market stat calls: {before}");
var assembly=Assembly.Load("Aetherion.CaravanPlanning");
Check(!assembly.GetReferencedAssemblies().Any(a=>a.Name.StartsWith("ColonyTogether") || a.Name.StartsWith("RimworldMultiplayer")),
    "standalone DLL has no multiplayer assembly dependency");
var type=assembly.GetType("Aetherion.CaravanPlanning.Accelerator");
object Call(string method,params object[] args)=>type==null?null:AccessTools.Method(type,method).Invoke(null,args);
Call("Install",new Harmony("probe.caravan"));
Fake.Values=0;
object[] scope={null,null};
Call("Begin",scope);
Check(expected.SequenceEqual(Sort()),"unchanged item ordering and stable ties");
Console.WriteLine($"Scoped market stat calls: {Fake.Values}");
Check(Fake.Values==rows.Length,"one market stat read per item during the sort");
var pathing=(WorldPathing)RuntimeHelpers.GetUninitializedObject(typeof(WorldPathing));
WorldPath Search(int dest)=>(WorldPath)Call("EstimatePath",pathing,(PlanetTile)5,(PlanetTile)dest,null,null);
var route=Search(8);
var nodes=route.NodesReversed.ToArray();
route.Dispose();
using var eta=Search(8);
Check(Fake.Paths==1 && route!=eta && eta.NodesReversed.SequenceEqual(nodes) && eta.TotalCost==42 &&
      eta.NodesLeftCount==3 && eta.inUse,"food and ETA reuse the search with separately disposable results");
using var changed=Search(9);
Check(Fake.Paths==2 && changed.LastNode.tileId==9,"destination change forces a new search");
Call("End",scope[1]);
Fake.Values=0;
Sort();
Check(Fake.Values==before,"no market value cache outside caravan view");
Call("Begin",scope);
using var again=Search(9);
Check(Fake.Paths==3,"fresh path next GUI pass");
Fake.Fail=true;
Check(!Search(10).Found && !Search(10).Found && Fake.Paths==5,"unreachable paths are never reused");
var regular=rows[0].AnyThing;regular.stackCount=500;
var widget=(TransferableOneWayWidget)RuntimeHelpers.GetUninitializedObject(typeof(TransferableOneWayWidget));
object[] rowScope={widget,rows[0],null};
Call("StartRow",rowScope);
Check(rows[0].MaxCount==500,"caravan row starts with live stock");
regular.stackCount=499;
Check(rows[0].MaxCount==500 && rows[1].MaxCount==rows[1].AnyThing.stackCount,"only the displayed row reuses its stack total");
Call("SaveMass",widget,regular,3.25f);
object[] massArgs={widget,regular,0f};
Check(Call("ReadMass",massArgs) is false && (float)massArgs[2]==3.25f,"item mass reused by the same widget");
Call("EndRow",rowScope[2]);
Check(rows[0].MaxCount==499 && Call("ReadMass",massArgs) is true,"row exit clears count and mass before validation");
Check(Call("BedUnits",regular) is 0,"large non-bed stack skips all unit iterations");
var bed=(Building_Bed)RuntimeHelpers.GetUninitializedObject(typeof(Building_Bed));
bed.def=new ThingDef {building=new BuildingProperties {bed_caravansCanUse=true}};
bed.stackCount=4;
Check(Call("BedUnits",bed) is 4,"travel bed quantity preserved");
bed.def.building.bed_caravansCanUse=false;
Check(Call("BedUnits",bed) is 0,"stationary beds do not count");
Call("End",scope[1]);
foreach(var method in new[]{AccessTools.Method(typeof(Dialog_FormCaravan),"DoWindowContents"),
    AccessTools.Method(typeof(Dialog_FormCaravan),"SelectApproximateBestTravelSupplies"),
    AccessTools.PropertyGetter(typeof(Dialog_FormCaravan),"DaysWorthOfFood"),
    AccessTools.PropertyGetter(typeof(Dialog_FormCaravan),"TicksToArrive"),
    AccessTools.Method(typeof(TransferableComparer_MarketValue),"Compare")})
    Check(Harmony.GetPatchInfo(method)?.Owners.Contains("probe.caravan")==true,"patched "+method.Name);
Check(Call("SlowReport",12L,9L,1L,0L,0L,0L) == null, "normal passes produce no timing messages");
Check(Call("SlowReport",150L,111L,2L,14L,4L,12L) is string report &&
    report.Contains("sort=111") && report.Contains("selection=2") && report.Contains("food=14") &&
    report.Contains("ETA=4") && report.Contains("route=12"),"slow dialog reports distinct timing totals");
foreach(var method in new[]{AccessTools.Method(typeof(Dialog_FormCaravan),"Notify_TransferablesChanged"),
    AccessTools.Method(typeof(TransferableOneWayWidget),"CacheTransferables")})
    Check(Harmony.GetPatchInfo(method)?.Owners.Contains("probe.caravan")==true,"timed "+method.Name);
AnimalChecks.Run(Check);
QuantityChecks.Run(Check, args.Contains("--drag"), args.Contains("--drag-last"));
InventoryChecks.Run(Check);
OpeningChecks.Run(Check, args.Contains("--ct"));
StockChecks.Run(Check,args.Contains("--ct"));
TradeChecks.Run(Check);
Console.WriteLine($"PASS {checks} offline checks");

static class Fake
{
    internal static int Values,Paths;
    internal static bool Fail;
    public static bool Value(Thing __instance,ref float __result)
    {
        Values++;
        __result=(__instance.thingIDNumber*47)%97;
        return false;
    }
    public static bool Path(PlanetTile __0,PlanetTile __1,ref WorldPath __result)
    {
        Paths++;
        if(Fail){__result=WorldPath.NotFound;return false;}
        __result=new WorldPath{inUse=true};
        __result.AddNodeAtStart(__1);
        __result.AddNodeAtStart((PlanetTile)6);
        __result.AddNodeAtStart(__0);
        __result.SetupFound(42,null);
        return false;
    }
}
