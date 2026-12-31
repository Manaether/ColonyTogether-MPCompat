using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx, n) => File.Exists(Path.Combine(game,n.Name+".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game,n.Name+".dll")) : null;
int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    count++;
}

var size = new IntVec3(100, 1, 100);
Direction8Way Edge(int x, int z) => Route.Edge(new IntVec3(x,0,z), size);
Check(Edge(50,99)==Direction8Way.North && Edge(50,0)==Direction8Way.South, "north and south");
Check(Edge(99,50)==Direction8Way.East && Edge(0,50)==Direction8Way.West, "east and west");
Check(Edge(0,0)==Direction8Way.SouthWest && Edge(99,99)==Direction8Way.NorthEast, "corner headings");
Check(Edge(1,1)==Direction8Way.Invalid && Edge(100,50)==Direction8Way.Invalid && Edge(0,-1)==Direction8Way.Invalid, "interior and out of bounds rejected");
Check(Route.Arrival(new IntVec3(30,0,9),new IntVec3(60,1,60),new IntVec3(250,1,250),out var south).z==249 &&
    south==Rot4.South, "a southbound camp exit arrives at the north edge of a larger map");
Check(Route.Arrival(new IntVec3(90,0,50),size,new IntVec3(60,1,60),out var east).x==0 &&
    east==Rot4.East, "an eastbound home exit arrives at the west edge of a smaller map");
Check(Route.Rank(Direction8Way.North,Direction8Way.North)==0 &&
    Route.Rank(Direction8Way.North,Direction8Way.NorthEast)==1 &&
    Route.Rank(Direction8Way.North,Direction8Way.NorthWest)==2 &&
    Route.Rank(Direction8Way.North,Direction8Way.West)==3, "neighbour fallback wraps at north without a second-sector jump");

var vehiclesPath = Path.Combine(ws,"3014915404/1.7/Assemblies");
bool withVehicles = !args.Contains("--without-vehicles") && File.Exists(Path.Combine(vehiclesPath,"Vehicles.dll"));
if(withVehicles)
{
    AssemblyLoadContext.Default.Resolving += (ctx,n) => File.Exists(Path.Combine(vehiclesPath,n.Name+".dll"))
        ? ctx.LoadFromAssemblyPath(Path.Combine(vehiclesPath,n.Name+".dll")) : null;
    Assembly.LoadFrom(Path.Combine(vehiclesPath,"Vehicles.dll"));
}
var wt = Assembly.LoadFrom(Path.Combine(ws, "3546716725/1.6/Assemblies/WalkTheWorld.dll"));
var ct = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
var gate = AccessTools.Method(ct.GetType("ColonyTogether.NativeSimulationGate", true), "AllowTick");
Check(gate.Invoke(null, new object[]{"client",true}) is false &&
    gate.Invoke(null, new object[]{"host",true}) is true, "CT dedicated and client tick split");
var native = wt.GetType("WalkTheWorld.WalkTheWorld", true);
var tick = AccessTools.DeclaredMethod(native,"GameComponentTick",Type.EmptyTypes);
var h = new Harmony("isolated.wtw.probe");
void Stub(MethodBase method,string stub) => h.Patch(method, prefix: new HarmonyMethod(typeof(Stubs),stub));
foreach (string prop in new[]{"Available","InSession","IsHost"})
    Stub(AccessTools.PropertyGetter(typeof(Multiplayer),prop),nameof(Stubs.Flag));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"HostApiVersion"),nameof(Stubs.Version));
Stub(AccessTools.Method(typeof(Multiplayer),"RegisterAction",new[]{typeof(Type),typeof(string),typeof(int),typeof(ActionPolicy)}),nameof(Stubs.Register));
Stub(AccessTools.Method(typeof(Multiplayer),"RegisterLocalMethod",new[]{typeof(Type),typeof(string)}),nameof(Stubs.Accept));
Stub(AccessTools.Method(typeof(Multiplayer),"RegisterWindowRule"),nameof(Stubs.Accept));
Stub(AccessTools.Method(typeof(Multiplayer),"RegisterCompatibilityFor"),nameof(Stubs.Accept));
Stub(AccessTools.Method(typeof(Multiplayer),"RequestAction"),nameof(Stubs.Send));
Stub(AccessTools.Method(typeof(Log),"Message",new[]{typeof(string)}),nameof(Stubs.Log));
Stub(AccessTools.Method(typeof(Log),"Error",new[]{typeof(string)}),nameof(Stubs.Log));
var giddyFile=Path.Combine(ws,"3674332861/1.7/Assemblies/GiddyUpCore.dll");
bool withGiddy=File.Exists(giddyFile) && !args.Contains("--without-giddy");
HashSet<int> mounted=null;
Action<Pawn,string,Pawn> Link=null;
if(withGiddy)
{
    var gu=Assembly.LoadFrom(giddyFile);
    var storageType=gu.GetType("GiddyUp.ExtendedDataStorage",true);
    var storage=RuntimeHelpers.GetUninitializedObject(storageType);
    AccessTools.PropertySetter(storageType,"Singleton").Invoke(null,new[]{storage});
    var field=AccessTools.Field(storageType,"_extendedPawnDataStore");
    var records=(System.Collections.IDictionary)Activator.CreateInstance(field.FieldType);
    field.SetValue(storage,records);
    mounted=(HashSet<int>)AccessTools.Field(storageType,"isMounted").GetValue(null);
    var recordType=gu.GetType("GiddyUp.ExtendedPawnData",true);
    Link=(subject,name,value)=>
    {
        if(!records.Contains(subject.thingIDNumber))records.Add(subject.thingIDNumber,Activator.CreateInstance(recordType));
        AccessTools.PropertySetter(recordType,name).Invoke(records[subject.thingIDNumber],new object[]{value});
    };
    Stub(AccessTools.Method(gu.GetType("GiddyUp.MountUtility",true),"GoMount"),nameof(Stubs.Remount));
}
RuntimeHelpers.RunClassConstructor(typeof(Startup).TypeHandle);
Check(VehicleTravel.Available == withVehicles, "optional Vehicle Framework bindings match installed assemblies");
if(withVehicles) VehicleChecks.Run(Check);
var detector = AccessTools.DeclaredMethod(native,"GetLeavingPawn",Type.EmptyTypes);
bool Hooked(MethodInfo m) => Harmony.GetPatchInfo(m)?.Prefixes.Any(p=>p.owner==Startup.Id)==true;
Check(Hooked(tick) || Hooked(detector),"installed WTW departure hook");
Console.WriteLine("Guarded method: " + (Hooked(tick) ? tick.Name : detector.Name));
Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(UIRoot_Play),"UIRootUpdate"))?.Postfixes.Any(p=>p.owner==Startup.Id)==true,
    "installed real play UI hook outside simulation");
Check(Startup.NativeTick(),"single player keeps original travel");
Stubs.Session=true;
EdgeChecks.Run(Check);
ArrivalChecks.Run(Check);
Check(!Startup.NativeTick(),"server and client never use server screen selection");
if (Hooked(detector))
    Check(detector.Invoke(RuntimeHelpers.GetUninitializedObject(native),null)==null, "fallback stops original detection without consulting server selection");
var origin=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
int[] ids={11,22};
Startup.Submit(origin,48,ids,TravelIntent.Walk,-1,-1,null);
Check(Stubs.Payload is [Map submitted, 48, int[] group, 0, -1, -1] && submitted==origin && group.SequenceEqual(ids),
    "guest sends origin, target and explicit IDs without player identity");
Check(Startup.Travel(origin,48,ids)<0,"guest cannot execute a transfer");
Stubs.Host=true;
Check(Startup.Travel(null,48,ids)<0 && Startup.Travel(origin,-1,ids)<0,"missing origin or negative tile refused on host");
Check(HostTravel.ValidIds(ids) && !HostTravel.ValidIds(null) && !HostTravel.ValidIds(Array.Empty<int>()) &&
    !HostTravel.ValidIds(new[]{11,11}) && !HostTravel.ValidIds(Enumerable.Range(1,Route.MaxPawns+1).ToArray()),
    "bounded distinct non-empty party");
Check(HostTravel.Authorized(2,2,true,false,true) && !HostTravel.Authorized(2,3,true,false,true) &&
    !HostTravel.Authorized(0,0,true,false,true), "same group only with known owners");
Check(!HostTravel.Authorized(2,2,true,true,true) && !HostTravel.Authorized(2,2,false,false,true) &&
    !HostTravel.Authorized(2,2,true,false,false), "spectator, disconnect and control veto");
Check(HostTravel.AllowedDestination(false,false,false,false) && HostTravel.AllowedDestination(true,true,false,false),
    "empty land and authorized return");
Check(!HostTravel.AllowedDestination(true,false,false,false) && !HostTravel.AllowedDestination(false,false,true,false) &&
    !HostTravel.AllowedDestination(false,false,false,true), "foreign map, occupied tile and landmark refused");
Check(HostTravel.AuthorizedShared(0,-1,true,false,true,false) &&
    !HostTravel.AuthorizedShared(0,-1,true,false,true,null) &&
    !HostTravel.AuthorizedShared(0,-1,true,false,true,true), "shared authority requires explicit shared rules");
var codec = ct.GetType("ColonyTogether.ModActionValues",true);
object RoundTrip(object value)
{
    var t=value.GetType();
    var encoded=AccessTools.Method(codec,"Encode").Invoke(null,new object[]{value,t,0});
    return AccessTools.Method(codec,"Decode").Invoke(null,new object[]{encoded,t,0});
}
Check(((int[])RoundTrip(ids)).SequenceEqual(ids) && (int)RoundTrip(77)==77 && (int)RoundTrip(-3)==-3,
    "CT wire codec preserves party IDs, map ID and refusal");
Check(AccessTools.Method(codec,"Supported").Invoke(null,new object[]{typeof(Map),false,0}) is true,"CT accepts a map reference");
var rulesType = ct.GetType("ColonyTogether.SettlementData",true);
Check(AccessTools.PropertyGetter(ct.GetType("ColonyTogether.OwnershipContext",true),"Data").ReturnType==rulesType &&
    AccessTools.Method(ct.GetType("ColonyTogether.ColonyFactions",true),"ColonyOfMap",new[]{rulesType,typeof(Map)}).ReturnType==typeof(int),
    "real CT host map ownership signatures");
Check(typeof(Camp).IsAssignableFrom(wt.GetType("WalkTheWorld.VisitCell",true)), "WTW camp derives from RimWorld Camp");

// Drive the actual request handler. Replace only game lookups, map geometry and
// the destructive game operations with disposable objects and effect counters.
void Property(Type owner,string name,string stub) => Stub(AccessTools.PropertyGetter(owner,name),stub);
void HostStub(string name) => Stub(AccessTools.Method(typeof(HostTravel),name),name);
Property(typeof(Multiplayer),"CurrentPlayer",nameof(Stubs.Slot));
Property(typeof(Multiplayer),"Players",nameof(Stubs.Roster));
Property(typeof(Thing),"Spawned",nameof(Stubs.Spawned));
Property(typeof(Thing),"Map",nameof(Stubs.MapOf));
Property(typeof(Thing),"Faction",nameof(Stubs.FactionOf));
Property(typeof(Faction),"OfPlayer",nameof(Stubs.PlayerFaction));
Stub(AccessTools.Method(typeof(Multiplayer),"ControlRefusal"),nameof(Stubs.Permission));
Stub(AccessTools.Method(typeof(Multiplayer),"ThingColony"),nameof(Stubs.Owner));
Stub(AccessTools.Method(typeof(Multiplayer),"ColonyScope"),nameof(Stubs.Scope));
Stub(AccessTools.Method(typeof(ThingOwnerUtility),"GetAllThingsRecursively",new[]{typeof(IThingHolder),typeof(bool)}),nameof(Stubs.Cargo));
foreach (var name in new[]{"Rules","OwnMap","Destination","Generate","Arrivals"}) HostStub(name);
Stub(AccessTools.Method(typeof(Route),"TryTarget"),nameof(Stubs.Target));
// Caravan's static icon lookup requires a content database only present in the game.
Stub(AccessTools.Method(typeof(ContentFinder<UnityEngine.Texture2D>),"Get",new[]{typeof(string),typeof(bool)}),nameof(Stubs.SkipIcon));
Stub(AccessTools.Method(typeof(CaravanExitMapUtility),"ExitMapAndCreateCaravan",new[]{typeof(IEnumerable<Pawn>),typeof(Faction),typeof(PlanetTile),typeof(PlanetTile),typeof(PlanetTile),typeof(bool)}),nameof(Stubs.Exit));
Stub(AccessTools.Method(typeof(CaravanEnterMapUtility),"Enter",new[]{typeof(Caravan),typeof(Map),typeof(Func<Pawn,IntVec3>),typeof(CaravanDropInventoryMode),typeof(bool)}),nameof(Stubs.Enter));
AccessTools.Field(typeof(UnityData),"mainThreadId").SetValue(null,Environment.CurrentManagedThreadId);
Stubs.Here = origin;
origin.info=new MapInfo();
origin.mapPawns=(MapPawns)RuntimeHelpers.GetUninitializedObject(typeof(MapPawns));
AccessTools.Field(typeof(MapPawns),"pawnsSpawned").SetValue(origin.mapPawns,Stubs.Pawns);
int Travel(int tile=48) => Startup.Travel(origin,tile,ids);
Check(Task.Run(()=>Travel()).GetAwaiter().GetResult()==-1 && Stubs.Generations==0, "worker thread cannot create a map");
Check(Startup.Travel(origin,48,new[]{99})==-1, "stale pawn ID rejected");
Stubs.Foreign=true;
Check(Travel()==-2, "one foreign passenger rejects the entire group");
Stubs.Foreign=false; Stubs.Denied=true;
Check(Travel()==-2, "live CT permission veto before generation");
Stubs.Denied=false;
Check(Travel(47)==-3, "client cannot substitute a different destination");
Stubs.Occupied=true;
Check(Travel()==-4 && Stubs.Generations==0 && Stubs.Exits==0, "no generation or exit on invalid requests");
Stubs.Occupied=false; Stubs.Revoke=true;
Check(Travel()==-2 && Stubs.Generations==1 && Stubs.Exits==0, "permission revoked during generation prevents exit");
Stubs.Denied=false; Stubs.Revoke=false; Stubs.NoEntry=true;
Check(Travel()==-6 && Stubs.Exits==0,"no entry cells keeps the full party at origin");
Stubs.NoEntry=false;
Check(Travel()==77 && Stubs.Exits==1 && Stubs.Entries==1,"one simulated transfer of both colonists to confirmed map");
Check(Travel()==-1 && Stubs.Exits==1 && Stubs.Entries==1,"repeated request after departure cannot transfer twice");
if (withVehicles) VehicleHostChecks.Run(Check, origin);
// Run the actual host settlement branch against a disposable world object list.
// Simulate diplomacy, negotiator eligibility and the destructive native effects.
Property(typeof(Find),"WorldObjects",nameof(Stubs.Objects));
Property(typeof(Find),"Maps",nameof(Stubs.Maps));
Property(typeof(MapParent),"Map",nameof(Stubs.Loaded));
Property(typeof(WorldObject),"Spawned",nameof(Stubs.Spawned));
Stub(AccessTools.Method(typeof(Multiplayer),"MessagesFor"),nameof(Stubs.Scope));
Stub(AccessTools.Method(typeof(SettlementTravel),"Describe"),nameof(Stubs.Offer));
Stub(AccessTools.Method(typeof(CaravanVisitUtility),"SettlementVisitedNow"),nameof(Stubs.Visited));
Stub(AccessTools.Method(typeof(CaravanArrivalAction_Trade),"CanTradeWith"),nameof(Stubs.NativeTrade));
Stub(AccessTools.Method(typeof(CaravanArrivalAction_AttackSettlement),"CanAttack"),nameof(Stubs.NativeAttack));
Stub(AccessTools.Method(typeof(SettlementUtility),"AttackNow"),nameof(Stubs.Raid));
Stubs.InitTown();
CameraChecks.Run(Check,origin);
Stubs.Here=origin;
int Visit(TravelIntent intent, int town=55, int faction=5) => Startup.Travel(origin,48,ids,(int)intent,town,faction);
Startup.Submit(origin,48,ids,TravelIntent.AttackFriendly,55,5,null);
Check(Stubs.Payload is [Map,48,int[],3,55,5],"v4 binds friendly attack, settlement and faction");
Check(Visit((TravelIntent)99)==-9 && Visit(TravelIntent.Walk)==-9,"unknown intent and walk with settlement data rejected");
Check(Visit(TravelIntent.Trade,54)==-9 && Visit(TravelIntent.AttackFriendly,55,6)==-9,"changed settlement or faction refused");
Stubs.Foreign=true;
Check(Visit(TravelIntent.Trade)==-2,"foreign passenger cannot join a visit");
Stubs.Foreign=false;
Stubs.Town.Faction.def.isPlayer=true;
Check(Visit(TravelIntent.AttackFriendly)==-9,"player settlement refused");
Stubs.Town.Faction.def.isPlayer=false;
Stubs.World.AllWorldObjects.Add(Stubs.Town);
Check(Visit(TravelIntent.Trade)==-9,"overlapping world objects refused");
Stubs.World.AllWorldObjects.RemoveAt(1);
Stubs.Battle=origin;
Check(Visit(TravelIntent.AttackFriendly)==-9,"existing raid map refused");
Stubs.Battle=null;
Stubs.Trade=false;
Check(Visit(TravelIntent.Trade)==-10,"unavailable trade or missing negotiator refused");
Stubs.Trade=true;
Check(Visit(TravelIntent.Attack)==-11,"ordinary attack cannot target a friendly settlement");
Stubs.Hostile=true;
Check(Visit(TravelIntent.Trade)==-10 && Visit(TravelIntent.AttackFriendly)==-11,"hostility blocks trade and stale friendly confirmation");
Stubs.Attack=false;
Check(Visit(TravelIntent.Attack)==-11,"attack unavailable during cooldown");
Stubs.Attack=true; Stubs.Revoke=true;
Check(Visit(TravelIntent.Attack)==-2 && Stubs.Exits==1,"permission revoked before departure, all denials before exit");
Stubs.Denied=Stubs.Revoke=Stubs.Hostile=false;
Check(Visit(TravelIntent.Trade)==82 && Stubs.Trades==1 && Stubs.Raids==0 && Stubs.Exits==2,"trade returns only the native stationary caravan");
Check(Visit(TravelIntent.Trade)==-1 && Stubs.Exits==2,"replayed trade does not form a second caravan");
Stubs.Here=origin; Stubs.Hostile=true;
Check(Visit(TravelIntent.Attack)==88 && Stubs.Raids==1 && Stubs.Exits==3,"hostile attack returns the raid map");
Check(Visit(TravelIntent.Attack)==-1 && Stubs.Raids==1,"replayed raid rejected");
Stubs.Battle=null; Stubs.Here=origin; Stubs.Hostile=false;
Check(Visit(TravelIntent.AttackFriendly)==88 && Stubs.Raids==2,"separately confirmed friendly attack");
Stubs.Battle=null; Stubs.Here=origin; Stubs.RefuseNative=true;
Check(Visit(TravelIntent.Trade)==-12 && Stubs.Exits==5 && Stubs.Raids==2,"late native refusal signals recovery without fallback attack");
// A raid map belongs to the NPC. Only edge retreat is allowed from here.
Stubs.Unowned=true; Stubs.Battle=origin; origin.info.parent=Stubs.Town; Stubs.Here=origin;
Check(Visit(TravelIntent.AttackFriendly)==-13,"cannot chain attacks from an NPC map");
Stubs.NoEntry=true;
Check(Travel()==-6,"NPC settlement can be a retreat origin");
var ruins=(DestroyedSettlement)RuntimeHelpers.GetUninitializedObject(typeof(DestroyedSettlement));
AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(ruins,Stubs.Town.Faction);
origin.info.parent=ruins;
Stubs.Town.Faction.defeated=true;
Check(Travel()==-6,"retreat still reaches entry validation after settlement defeat");
Stubs.Town.Faction.def.isPlayer=true;
Check(Travel()==-13,"unowned player maps cannot be used for retreat");
// Exercise CT's installed ownership and diplomacy lookups with disposable records.
var data = Activator.CreateInstance(rulesType);
object Add(string list, string record, params (string name,object value)[] fields)
{
    var t=ct.GetType("ColonyTogether."+record,true);
    var obj=Activator.CreateInstance(t);
    foreach(var field in fields) t.GetField(field.name).SetValue(obj,field.value);
    ((System.Collections.IList)rulesType.GetField(list).GetValue(data)).Add(obj);
    return obj;
}
Stubs.LiveData=data;
Stubs.Town.Faction.defeated=false;
origin.info.parent=Stubs.Town;
origin.uniqueID=29;
Add("Sites","SettlementRecord",("Id",2),("MapId",33),("FactionId",Faction.OfPlayer.loadID));
var site=Add("Sites","SettlementRecord",("Id",1),("MapId",29),("FactionId",5));
var pact=Add("Pacts","ColonyPactRecord",("A",1),("B",2),("Allied",true));
void Alliance(bool value)=>pact.GetType().GetField("Allied").SetValue(pact,value);
Stub(AccessTools.Method(typeof(FactionUtility),"HostileTo",new[]{typeof(Faction),typeof(Faction)}),nameof(Stubs.Relations));
Stub(AccessTools.Method(typeof(PlayerVisits),"ValidHome"),nameof(Stubs.Home));
Stub(AccessTools.Method(typeof(EnterCooldownCompUtility), "EnterCooldownBlocksEntering"),nameof(Stubs.Cooldown));
Stubs.NoEntry=false;
Check(Travel()==77,"visitor can leave an allied settlement with their own party");
Stubs.Here=origin; Alliance(false);
Check(Travel()==77,"peaceful visitor can still leave after the alliance ends");
Stubs.Here=origin; Stubs.Hostile=true;
Check(Travel()==-13,"hostile settlement cannot use peaceful withdrawal");
Stubs.Hostile=false; Stubs.Foreign=true;
Check(Travel()==-2,"cannot take a resident along on departure");
Stubs.Foreign=false;
Check(Visit(TravelIntent.Attack)==-13,"visitor cannot launch a raid from another colony");
Stubs.Unowned=false;
var home=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
home.info=new MapInfo{parent=Stubs.Town};home.uniqueID=29;
origin.uniqueID=33;
Stubs.Battle=home;
int Allied()=>Visit(TravelIntent.VisitAlly);
int exits=Stubs.Exits, generations=Stubs.Generations;
Startup.Submit(origin,48,ids,TravelIntent.VisitAlly,55,5,null);
Check(Stubs.Payload is [Map,48,int[],4,55,5],"visit binds player settlement and faction to its own intent");
Check(Allied()==-14,"non-allied entry rejected");
Alliance(true);
Check(Visit(TravelIntent.VisitAlly,54)==-14 && Visit(TravelIntent.VisitAlly,55,6)==-14,"stale home or faction rejected");
Stubs.Battle=null;
Check(Allied()==-14,"unloaded ally never triggers camp generation");
Stubs.Battle=home;Stubs.Blocked=true;
Check(Allied()==-14,"entry cooldown respected");
Stubs.Blocked=false; Stubs.Hostile=true;
Check(Allied()==-14,"hostile player entry refused despite pact");
Stubs.Hostile=false;
site.GetType().GetField("MapId").SetValue(site,100);
Check(Allied()==-14,"unregistered player map refused despite matching parent");
site.GetType().GetField("MapId").SetValue(site,29);
site.GetType().GetField("Retired").SetValue(site,true);
Check(Allied()==-14,"retired home refused");
site.GetType().GetField("Retired").SetValue(site,false);
Stubs.OnRecheck=()=>Alliance(false);
Check(Allied()==-14 && Stubs.Exits==exits && Stubs.Generations==generations,"alliance revoked before exit cancels without effects");
Alliance(true);
Check(Allied()==29 && Stubs.Exits==exits+1 && Stubs.Here==home,"enter the loaded ally map once with the same party");
Check(Allied()==-1 && Stubs.Exits==exits+1,"replay cannot move visitors twice");
Stubs.Here=origin; Stubs.Defer=true;
Check(Allied()==-16 && Stubs.Exits==exits+2 && Stubs.Here==null,"deferred CT arrival leaves one intact caravan without retry");
// Walk This Tile uses the native VisitCell parent without assigning a faction.
var visitType=wt.GetType("WalkTheWorld.VisitCell",true);
var camp=(Camp)RuntimeHelpers.GetUninitializedObject(visitType);
AccessTools.Field(typeof(WorldObject),"tile").SetValue(camp,(PlanetTile)47);
camp.def=new WorldObjectDef{defName="ExplorationTile",worldObjectClass=visitType,canBePlayerHome=false};
origin.info.parent=camp;
origin.uniqueID=84;
Stubs.Here=Stubs.Battle=origin;
Stubs.Unowned=true; Stubs.Defer=false;
int beforeTile=Stubs.Exits;
Check(Travel()==77 && Stubs.Exits==beforeTile+1 && camp.Faction==null,"walk out of a neutral Walk This Tile map without claiming it");
Check(Travel()==-1 && Stubs.Exits==beforeTile+1,"cannot repeat departure from Walk This Tile");
Stubs.Here=origin;
Check(Visit(TravelIntent.AttackFriendly)==-13 && Visit(TravelIntent.VisitAlly)==-13,"neutral exploration does not authorize settlement actions");
Stubs.Foreign=true;
Check(Travel()==-2,"cannot take another player's pawn from an exploration map");
Stubs.Foreign=false; Stubs.Occupied=true;
Check(Travel()==-4,"normal destination checks apply to Walk This Tile");
Stubs.Occupied=false;
Check(Travel(47)==-3,"exploration departure still requires the correct edge");
origin.uniqueID=29;
Check(Travel()==-13,"registered maps are not neutral exploration");
site.GetType().GetField("Retired").SetValue(site,true);
Check(Travel()==-13,"retired colony sites cannot become exploration exits");
site.GetType().GetField("Retired").SetValue(site,false);
origin.uniqueID=84;
camp.def.defName="Camp";
Check(Travel()==-13,"ordinary camps cannot use the exploration exit");
camp.def.defName="ExplorationTile";
var ordinary=(Camp)RuntimeHelpers.GetUninitializedObject(typeof(Camp));
ordinary.def=camp.def; origin.info.parent=ordinary;
Check(Travel()==-13,"the exploration def alone is insufficient");
origin.info.parent=camp; Stubs.Battle=home;
Check(Travel()==-13,"stale exploration parent rejected");
Stubs.Battle=origin;
Stubs.OnRecheck=()=>AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(camp,Stubs.Town.Faction);
Check(Travel()==-13 && Stubs.Exits==beforeTile+1,"a faction claiming the map before exit cancels travel");
origin.info.parent=Stubs.Town; origin.uniqueID=33;
Stubs.Battle=home; Stubs.Unowned=false;
SiteChecks.Run(Check,h,origin,withVehicles);
WorldChecks.Run(Check,h,wt,camp,origin);
Stubs.Here=origin;Stubs.Battle=home;Stubs.Unowned=false;
if(!withGiddy){Console.WriteLine($"PASS {count} isolated walk checks without Giddy-Up.");return;}
// A real Giddy-Up storage record and mounted cache. The RPC contains only the two riders.
Stubs.Defer=false;
Stubs.Here=origin;
var rider=Stubs.Pawns[0];
var other=Stubs.Pawns[1];
var animal=Stubs.NewPawn(33);
animal.def.race=new RaceProperties{intelligence=Intelligence.Animal};
Property(typeof(RaceProperties),"Animal",nameof(Stubs.Animal));
var roster=new List<Pawn>(Stubs.Pawns){animal};
AccessTools.Field(typeof(MapPawns),"pawnsSpawned").SetValue(origin.mapPawns,roster);
Link(rider,"ReservedMount",animal);
Check(Allied()==29 && Stubs.LastParty.SequenceEqual(Stubs.Pawns),"a reservation alone never takes a mount");
Stubs.Here=origin;
Link(rider,"Mount",animal);
Link(animal,"Rider",rider);
mounted.Add(11);
Stubs.AfterExit=()=>{mounted.Remove(11);Link(rider,"Mount",null);Link(animal,"Rider",null);};
Check(Allied()==29 && Stubs.LastParty.SequenceEqual(roster),"a mounted colonist brings the animal through allied entry without selecting it");
Check(Stubs.Remounts.Count==1 && Stubs.Remounts[0]==(rider,animal),"same rider remounts the exact animal after arrival");
Stubs.Here=origin;
Stubs.AfterExit=null;
Link(rider,"Mount",animal);Link(animal,"Rider",rider);mounted.Add(11);
int before=Stubs.Exits;
Stubs.ForeignMount=true;
Check(Travel()==-2 && Stubs.Exits==before,"foreign mount blocks the whole departure");
Stubs.ForeignMount=false;
var healthState=AccessTools.GetDeclaredFields(typeof(Pawn_HealthTracker)).Single(f=>f.FieldType.Name=="PawnHealthState");
healthState.SetValue(animal.health,Enum.Parse(healthState.FieldType,"Down"));
Check(Travel()==-17 && Stubs.Exits==before,"a downed mount prevents departure");
healthState.SetValue(animal.health,Enum.Parse(healthState.FieldType,"Mobile"));
Stubs.RefuseAnimal=true;
Check(Travel()==-2 && Stubs.Exits==before,"CT control veto on mount blocks both travellers");
Stubs.RefuseAnimal=false;
Link(animal,"Rider",other);
Check(Travel()==-17 && Stubs.Exits==before,"stale reverse rider link blocks travel");
Link(animal,"Rider",rider);
Stubs.OnRecheck=()=>mounted.Clear();
Check(Travel()==-17 && Stubs.Exits==before,"dismount during target validation leaves everyone at origin");
mounted.Add(11);
Stubs.NoEntry=true;
Check(Travel()==-6 && Stubs.Exits==before,"missing arrival space keeps mount and rider together");
Stubs.NoEntry=false;
Stubs.Defer=true;
Check(Allied()==-16 && Stubs.LastParty.SequenceEqual(roster) && Stubs.Remounts.Count==1,"held caravan contains the mount and does not remount prematurely");
Stubs.Here=origin;
Stubs.Defer=false;
Stubs.AfterExit=()=>{mounted.Clear();Link(rider,"Mount",null);Link(animal,"Rider",null);};
Check(Travel()==77 && Stubs.LastParty.SequenceEqual(roster) && Stubs.Remounts.Count==2,"ordinary edge travel moves and remounts a mixed party");
Stubs.Here=origin;
var second=Stubs.NewPawn(44);
second.def.race=animal.def.race;
roster.Add(second);
void MountPair()
{
    mounted.UnionWith(new[]{11,22});
    Link(rider,"Mount",animal); Link(animal,"Rider",rider);
    Link(other,"Mount",second); Link(second,"Rider",other);
}
MountPair();
var party=MountedParty.Capture(Stubs.Pawns.ToArray(),origin);
var hook=AccessTools.Method(typeof(MountedParty),"UseNativeMounts");
bool NativeMounts(List<Pawn> list)=>(bool)hook.Invoke(null,new object[]{list});
party.Enter(()=>Check(!NativeMounts(roster) && NativeMounts(Stubs.Pawns),
    "suppress historical reservations only for the exact party entering now"));
Check(NativeMounts(roster),"Giddy-Up keeps its normal behavior for unrelated caravans");
// Native Giddy-Up caravan entry auto-mounts reservations. An animal still at home must never be selected.
var travelling=new List<Pawn>{rider,other,animal};
Link(rider,"ReservedMount",animal); Link(other,"ReservedMount",second);
Link(animal,"Rider",null);
object[] captured={travelling};
MountedParty.EnterCaravan(travelling.ToArray(),()=>
{
    Check(hook.Invoke(null,captured) is true && ((List<Pawn>)captured[0]).SequenceEqual(new[]{rider}) &&
        travelling.Count==3,"Walk This Tile only remounts a reserved animal that actually arrived");
    Check(NativeMounts(roster),"a nested unrelated caravan retains its own Giddy-Up behavior");
});
object[] ordinaryEntry={travelling};
Check(hook.Invoke(null,ordinaryEntry) is true && ReferenceEquals(ordinaryEntry[0],travelling),
    "normal caravan entry is restored outside Walk This Tile");
MountPair();
Stubs.AfterExit=()=>{
    mounted.Clear();Link(rider,"Mount",null);Link(animal,"Rider",null);
    Link(other,"Mount",null);Link(second,"Rider",null);
};
Check(Travel()==77 && Stubs.LastParty.SequenceEqual(roster) && Stubs.Remounts.TakeLast(2).SequenceEqual(new[]{(rider,animal),(other,second)}),
    "two riders keep distinct mounts in one crossing");
AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(camp,null);
origin.info.parent=camp; origin.uniqueID=84;
Stubs.Here=Stubs.Battle=origin; Stubs.Unowned=true;
MountPair();
int remountCount=Stubs.Remounts.Count;
Check(Travel()==77 && Stubs.LastParty.SequenceEqual(roster) && Stubs.Remounts.Count==remountCount+2 &&
    Stubs.Remounts.TakeLast(2).SequenceEqual(new[]{(rider,animal),(other,second)}) && camp.Faction==null,
    "both riders leave Walk This Tile with their original mounts and no change of ownership");
origin.info.parent=Stubs.Town; origin.uniqueID=33; Stubs.Unowned=false;
Stubs.Here=origin;
MountPair();
Stubs.Battle=null;Stubs.RefuseNative=false;Stubs.Town.Faction.def.isPlayer=false;
Stubs.Hostile=false;
int mountedCount=Stubs.Remounts.Count;
Check(Visit(TravelIntent.Trade)==82 && Stubs.LastParty.SequenceEqual(roster) && Stubs.Remounts.Count==mountedCount,
    "trading caravan keeps the animals without trying to ride them off-map");
Check(EdgeUI.MatchesTrade(ids,roster) && EdgeUI.MatchesTrade(ids,Stubs.Pawns) &&
    !EdgeUI.MatchesTrade(ids,new(){rider,animal}) && !EdgeUI.MatchesTrade(ids,new(){rider,other,Stubs.NewPawn(46)}) &&
    !EdgeUI.MatchesTrade(ids,new(){rider,other,animal,animal}),"guest identifies mounted trade caravan but rejects wrong or duplicate passengers");
Stubs.Here=origin;
MountPair();
Stubs.Hostile=true;
Check(Visit(TravelIntent.Attack)==88 && Stubs.LastParty.SequenceEqual(roster) &&
    Stubs.Remounts.Count==mountedCount+2,"both mounts travel on a settlement attack");
Stubs.World.AllWorldObjects.Clear();
Stubs.World.AllWorldObjects.Add(SiteChecks.Objective);
Stubs.Battle=null; Stubs.Here=origin; Stubs.LiveData=data;
MountPair();
Check(Visit(TravelIntent.VisitSite,122,-1)==94 && Stubs.LastParty.SequenceEqual(roster) &&
    Stubs.Remounts.Count==mountedCount+4,"both riders and their animals enter a quest site once");
Console.WriteLine($"PASS {count} isolated walk checks. No live map or network session.");

public static class Stubs
{
    internal static Pawn[] LastParty;
    internal static bool ForeignMount, RefuseAnimal;
    internal static Action AfterExit;
    internal static readonly List<(Pawn,Pawn)> Remounts=new();
    public static bool Remount(Pawn __0,Pawn __1,object __2)
    {
        if(__2.ToString()!="Instant" || Here==null)throw new Exception("invalid remount");
        Remounts.Add((__0,__1));return false;
    }
    internal static Settlement Town;
    internal static WorldObjectsHolder World;
    internal static Map Battle;
    internal static bool Hostile, Trade=true, Attack=true, RefuseNative;
    internal static int Raids, Trades;
    public static void InitTown()
    {
        World=(WorldObjectsHolder)RuntimeHelpers.GetUninitializedObject(typeof(WorldObjectsHolder));
        Town=(Settlement)RuntimeHelpers.GetUninitializedObject(typeof(Settlement));
        Town.ID=55;
        var npc=NewFaction(); npc.def.isPlayer=false; npc.loadID=5;
        AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(Town,npc);
        AccessTools.Field(typeof(WorldObject),"tile").SetValue(Town,(PlanetTile)48);
        AccessTools.Field(typeof(WorldObjectsHolder),"worldObjects").SetValue(World,new List<WorldObject>{Town});
    }
    public static bool Objects(ref WorldObjectsHolder __result){__result=World;return false;}
    internal static object LiveData;
    internal static bool Blocked, Defer;
    internal static Action OnRecheck;
    public static bool Relations(ref bool __result){__result=Hostile;return false;}
    public static bool Cooldown(ref bool __result){__result=Blocked;return false;}
    public static bool Home(Map __0,ref bool __result){__result=__0!=null && __0==Battle;return false;}
    public static bool Maps(ref List<Map> __result){__result=Battle==null?new():new(){Battle};return false;}
    public static bool Loaded(ref Map __result){__result=Battle;return false;}
    internal static bool Offer(ref VisitOffer __result)
    {
        __result=new(Town.ID,Town.Faction.loadID,"Outpost","NPC",Hostile,Trade,Attack);
        Denied=Revoke;return false;
    }
    public static bool Visited(ref Settlement __result){__result=Town;return false;}
    public static bool NativeTrade(ref FloatMenuAcceptanceReport __result){Trades++;__result=!RefuseNative;return false;}
    public static bool NativeAttack(ref FloatMenuAcceptanceReport __result){__result=!RefuseNative;return false;}
    public static bool Raid(Caravan __0,Settlement __1)
    {
        if (__1!=Town || __0.ID!=82) throw new Exception("wrong settlement or caravan");
        Battle=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        Battle.info=new MapInfo{parent=Town}; Battle.uniqueID=88;
        Here=Battle;Raids++;return false;
    }
    internal static Map Here;
    internal static bool Unowned, Foreign, Denied, Occupied, Revoke, NoEntry;
    internal static int Generations, Exits, Entries;
    private static Map target;
    internal static Map NewExploration;
    private static readonly Faction faction = NewFaction();
    private static readonly FakeRules data = new();
    public class FakeRules { public bool Active => true; }
    internal static readonly List<Pawn> Pawns = new(){ NewPawn(11),NewPawn(22) };
    internal static Pawn NewPawn(int id)
    {
        var pawn=(Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        pawn.thingIDNumber=id;
        pawn.health=(Pawn_HealthTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_HealthTracker));
        var state=AccessTools.GetDeclaredFields(typeof(Pawn_HealthTracker)).Single(f=>f.FieldType.Name=="PawnHealthState");
        state.SetValue(pawn.health,Enum.Parse(state.FieldType,"Mobile"));
        pawn.def=new ThingDef { defName="ProbePawn" };
        return pawn;
    }
    private static Faction NewFaction()
    {
        var f=(Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
        f.def=new FactionDef{isPlayer=true};return f;
    }
    public static bool Slot(ref int __result){__result=7;return false;}
    public static bool Roster(ref IReadOnlyList<MpPlayer> __result)
    {
        __result=new[]{(MpPlayer)Activator.CreateInstance(typeof(MpPlayer),BindingFlags.Instance|BindingFlags.NonPublic,null,
            new object[]{7,"probe",0,false,false,true,2},null)};
        return false;
    }
    public static bool Animal(RaceProperties __instance,ref bool __result){__result=__instance.intelligence==Intelligence.Animal;return false;}
    public static bool Spawned(object __instance,ref bool __result){__result=VehicleHostChecks.Spawned(__instance);return false;}
    public static bool MapOf(ref Map __result){__result=Here;return false;}
    public static bool FactionOf(ref Faction __result){__result=faction;return false;}
    public static bool PlayerFaction(ref Faction __result){__result=faction;return false;}
    public static bool Permission(object __1,ref string __result){__result=Denied||(RefuseAnimal && ((Pawn)__1).thingIDNumber==33)?"veto":"";return false;}
    public static bool Owner(object __0,ref int __result){__result=(Foreign && ((Pawn)__0).thingIDNumber==22)||(ForeignMount && ((Pawn)__0).thingIDNumber==33)?3:2;return false;}
    public static bool Scope(ref IDisposable __result){__result=null;return false;}
    public static bool Cargo(IThingHolder __0,ref List<Thing> __result){__result=VehicleHostChecks.Contents(__0);return false;}
    private static Action NextCheck;
    public static bool Rules(ref object __result){__result=LiveData??data;var action=OnRecheck;OnRecheck=null;NextCheck?.Invoke();NextCheck=action;return false;}
    public static bool OwnMap(ref bool __result){__result=!Unowned;return false;}
    public static bool Target(ref int __2, ref bool __result){__2=48;__result=true;return false;}
    public static bool Destination(ref Map __4,ref bool __result){__4=target;__result=!Occupied;return false;}
    public static bool Generate(ref Map __result)
    {
        Generations++;
        if (NewExploration != null)
        {
            if (NewExploration.ParentFaction!=Faction.OfPlayer) throw new Exception("wrong exploration owner");
            World.AllWorldObjects.Add(NewExploration.Parent);
            Battle=__result=NewExploration;
            return false;
        }
        target=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        target.info=new MapInfo();target.uniqueID=77;
        __result=target;Denied=Revoke;return false;
    }
    public static bool Arrivals(Pawn[] __2,ref Dictionary<Pawn,IntVec3> __result)
    {
        __result=NoEntry?null:__2.ToDictionary(p=>p,p=>new IntVec3(p.thingIDNumber,0,1));return false;
    }
    public static bool SkipIcon()=>false;
    public static bool Exit(IEnumerable<Pawn> __0,PlanetTile __2,PlanetTile __3,PlanetTile __4,ref Caravan __result)
    {
        LastParty=__0.ToArray(); AfterExit?.Invoke();
        if (__4.Valid || !LastParty.Take(Pawns.Count).SequenceEqual(Pawns)) throw new Exception("unexpected automatic path or passengers");
        Exits++;
        var caravan=(Caravan)RuntimeHelpers.GetUninitializedObject(typeof(Caravan));
        var contents=new ThingOwner<Pawn>(caravan);
        contents.InnerListForReading.AddRange(__0);
        AccessTools.Field(typeof(Caravan),"pawns").SetValue(caravan,contents);
        AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(caravan,faction);
        if (Town!=null)
        {
            if (__2.tileId!=(Here?.Parent is Camp ? 47 : 48) || __3!=__2) throw new Exception("unexpected placement");
            caravan.ID=82; caravan.pather=(Caravan_PathFollower)RuntimeHelpers.GetUninitializedObject(typeof(Caravan_PathFollower));
            AccessTools.Field(typeof(WorldObject),"tile").SetValue(caravan,__2);
            Here=null;
        }
        __result=caravan;return false;
    }
    public static bool Enter(Map __1,Func<Pawn,IntVec3> __2)
    {
        if ((__1!=target && __1!=Battle) || LastParty.Select(__2).Distinct().Count()!=LastParty.Length) throw new Exception("invalid arrival");
        if (!Defer) Here=__1;Entries++;return false;
    }
    internal static bool Session, Host;
    internal static object[] Payload;
    public static bool Flag(MethodBase __originalMethod,ref bool __result)
    {
        __result=__originalMethod.Name switch { "get_Available"=>true,"get_IsHost"=>Host,_=>Session };
        return false;
    }
    public static bool Version(ref int __result){__result=11;return false;}
    public static bool Accept(ref string __result){__result="applied|test";return false;}
    public static bool Register(Type __0, string __1, int __2, ActionPolicy __3, ref string __result)
    {
        if (__0==typeof(WorldCommands) && __1=="WalkTile" && __2==1 && __3==ActionPolicy.CancelNullArguments) {__result="test.tile";return false;}
        if (__0!=typeof(Startup)||__1!="Travel"||__2!=4||__3!=ActionPolicy.CancelNullArguments)
            throw new Exception("unexpected action contract");
        __result="test.edge";return false;
    }
    public static bool Send(string __0, int __1, object[] __2)
    {
        if (!((__0=="test.edge" && __1==4) || (__0=="test.tile" && __1==1))) throw new Exception("unexpected request");
        Payload=__2;return false;
    }
    public static bool Log(string __0){Console.WriteLine(__0);return false;}
}
