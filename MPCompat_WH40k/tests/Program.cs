using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WH40k;
using RimworldMultiplayer.Api;
using Verse;

int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    count++;
}
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
var mim = Assembly.LoadFrom(Path.Combine(ws, "3092884094/1.7/Assemblies/MIM40kFactions1.6.dll"));
var ct = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
var sync = typeof(RequisitionCooldownStore).Assembly.GetType("MPCompat_WH40k.RequisitionCooldownSync", true);
var relay = typeof(RequisitionCooldownStore).Assembly.GetType("MPCompat_WH40k.DialogsAndWorkbenchSync", true);
var util = mim.GetType("MIM40kFactions.Logistics.RequisitionUtility", true);
var component = mim.GetType("MIM40kFactions.Logistics.GameComponent_Logistics", true);
var entry = mim.GetType("MIM40kFactions.Logistics.RequisitionEntry", true);
var catalog = mim.GetType("MIM40kFactions.Logistics.RequisitionCatalogDef", true);
var nativeReady = AccessTools.PropertyGetter(util, "Ready");
var status = AccessTools.Method(util, "Status", new[] { typeof(Pawn), catalog, entry });
var request = AccessTools.Method(util, "Request", new[] { typeof(Pawn), catalog, entry });
MethodInfo M(Type type, string name) => AccessTools.Method(type, name);
void Field(Type type, string name, object value) => AccessTools.Field(type, name).SetValue(null, value);
Check(AccessTools.Field(component, "requisitionReadyTicks").FieldType == typeof(Dictionary<string,int>) &&
    nativeReady.ReturnType == typeof(Dictionary<string,int>), "native global logistics dictionary");
Check(M(entry, "Key").GetParameters().Single().ParameterType == catalog &&
    M(entry, "Key").ReturnType == typeof(string), "native key has no owner parameter");
Check(status.IsStatic && request.IsStatic && status.ReturnType == typeof(string) && request.ReturnType == typeof(void),
    "real requisition entry-point contract");
Check(AccessTools.PropertyGetter(ct.GetType("ColonyTogether.OwnershipContext", true), "Rules") != null &&
    AccessTools.PropertyGetter(ct.GetType("ColonyTogether.SettlementData", true), "Active").ReturnType == typeof(bool) &&
    AccessTools.PropertyGetter(ct.GetType("ColonyTogether.ColonyClocks", true), "WorldNow").ReturnType == typeof(int),
    "actual 0.63 ownership and shared world clock bindings");

var clocks = ct.GetType("ColonyTogether.ColonyClocks",true);
var clockView = ct.GetType("ColonyTogether.ColonyClockView",true);
var worldGetter = AccessTools.PropertyGetter(clocks,"WorldNow");
Check(AccessTools.Field(clocks,"synced") is { IsStatic:true, FieldType:var syncedType } && syncedType==typeof(bool) &&
    AccessTools.PropertyGetter(clocks,"Host").CreateDelegate<Func<bool>>() != null &&
    AccessTools.Method(clocks,"MapTick",new[]{typeof(Map)}).CreateDelegate<Func<Map,int>>() != null &&
    AccessTools.Method(clocks,"Of",new[]{typeof(Map)}).CreateDelegate<Func<Map,object>>() != null &&
    PatchProcessor.GetOriginalInstructions(worldGetter).Any(i=>i.Calls(M(clockView,"TickOfMap"))),
    "real CT host MapTick/Of bindings and client WorldNow view-clock lookup");
var prune = M(util,"Prune");
Check(PatchProcessor.GetOriginalInstructions(M(component,"ExposeData")).Any(i=>i.Calls(prune)) &&
    prune.GetParameters().Single().ParameterType==typeof(Dictionary<string,int>) &&
    AccessTools.PropertyGetter(util,"Catalogs")!=null && AccessTools.Field(entry,"cooldownDays").FieldType==typeof(float),
    "real MIM post-load pruning and duration metadata");
var api = ct.GetType("RimworldMultiplayer.Compat.CompatApi", true);
Check(AccessTools.Method(api, "RegisterHostField", new[] { typeof(Type), typeof(string) })?.ReturnType == typeof(string) &&
    AccessTools.Method(api, "RegisterLocalField", new[] { typeof(Type), typeof(string) })?.ReturnType == typeof(string) &&
    AccessTools.Method(api, "SendNow", new[] { typeof(object) })?.ReturnType == typeof(bool) &&
    typeof(GameComponent).IsAssignableFrom(typeof(RequisitionCooldownStore)),
    "CT authoritative/local field and GameComponent replication contract");
var shim = new Harmony("isolated.wh40k.requisition.probe");
var nativeRead = AccessTools.Method(typeof(Dictionary<string,int>), "TryGetValue");
var nativeWrite = AccessTools.PropertySetter(typeof(Dictionary<string,int>), "Item");
var nativeTicks = AccessTools.PropertyGetter(typeof(TickManager), "TicksGame");
foreach (var (method, isStatus) in new[] { (status, true), (request, false) })
{
    var original = PatchProcessor.GetOriginalInstructions(method);
    Check((bool)M(sync,"Matches").Invoke(null, new object[]{original,nativeReady,isStatus}), "exact IL contract: " + method.Name);
    var rewrite = M(sync,isStatus?"RewriteStatus":"RewriteRequest");
    var replacement = M(sync,isStatus?"ReadReady":"WriteReady");
    var transformed = (IEnumerable<CodeInstruction>)rewrite.Invoke(null,new object[]{original});
    var list = transformed.ToList();
    int at = list.FindIndex(i=>i.Calls(replacement));
    Check(at>0 && list[at-1].opcode==OpCodes.Ldarg_0 &&
        list.Count(i=>i.Calls(replacement))==1 &&
        !list.Any(i=>i.Calls(isStatus?nativeRead:nativeWrite)), "only native cooldown access gets pawn argument: "+method.Name);
    Check(list.Count(i=>i.Calls(M(sync,"Now")))==(isStatus?2:1) &&
        !list.Any(i=>i.Calls(nativeTicks)), "all cooldown tick reads use shared world clock: "+method.Name);
    shim.Patch(method,transpiler:new HarmonyMethod(rewrite));
    Check(Harmony.GetPatchInfo(method).Transpilers.Any(x=>x.owner==shim.Id), "transpiler applied against installed MIM: "+method.Name);
}

// No live game/server initialization. Stub ownership API and component lookup.
void Stub(MethodBase method,string name)=>shim.Patch(method,prefix:new HarmonyMethod(M(typeof(Stubs),name)));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"Available"),"Unavailable");
Stub(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),"Unavailable");
Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),"InSession");
Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"IsHost"),"IsHost");
Stub(M(typeof(Multiplayer),"ThingColony"),"ThingColony");
Stub(M(typeof(Multiplayer),"SendNow"),"SendNow");
Stub(AccessTools.PropertyGetter(typeof(RequisitionCooldownStore),"Of"),"Store");
Stub(nativeTicks,"NativeTick");
Field(sync,"rulesGetter",M(typeof(Stubs),"Rules"));
Field(sync,"activeGetter",AccessTools.PropertyGetter(typeof(Stubs.RulesState),"Active"));
Field(sync,"worldNow",(Func<int>)Stubs.WorldNow);
Field(sync,"installed",true);
Field(sync,"independentClocks",(Func<bool>)(()=>Stubs.Independent));
Field(sync,"clocksSynced",AccessTools.Field(typeof(Stubs),"Synced"));
Stub(M(sync,"HomeTicks"),"HomeTicks");
Field(sync,"catalogsGetter",M(typeof(Stubs),"Catalogs"));
Field(sync,"catalogEntries",AccessTools.Field(catalog,"entries"));
Field(sync,"entryThing",AccessTools.Field(entry,"thing"));
Field(sync,"entryKey",M(entry,"Key"));
Field(sync,"cooldownDays",AccessTools.Field(entry,"cooldownDays"));
var fakeCatalog=(Def)RuntimeHelpers.GetUninitializedObject(catalog);
fakeCatalog.defName="legacy";
var fakeEntry=RuntimeHelpers.GetUninitializedObject(entry);
var supply=(ThingDefCountClass)RuntimeHelpers.GetUninitializedObject(typeof(ThingDefCountClass));
supply.thingDef=(ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
supply.thingDef.defName="thing";
AccessTools.Field(entry,"thing").SetValue(fakeEntry,supply);
AccessTools.Field(entry,"cooldownDays").SetValue(fakeEntry,0.001f);
var entries=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entry));
entries.Add(fakeEntry);
AccessTools.Field(catalog,"entries").SetValue(fakeCatalog,entries);
Stubs.Catalog=fakeCatalog;

Pawn P(int id){ var p=(Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn)); p.thingIDNumber=id; return p; }
var p1=P(101);var p2=P(201);var p3=P(102);var unknown=P(0);
var legacy=new Dictionary<string,int>{{"legacy:thing:",200}};
Field(sync,"nativeDictionary",(Func<Dictionary<string,int>>)(()=>legacy));
var store=new RequisitionCooldownStore(null);
Stubs.State=store;
var read=M(sync,"ReadReady");var write=M(sync,"WriteReady");
int? Read(Pawn pawn,string key)
{
    object[] args={legacy,key,0,pawn};
    return (bool)read.Invoke(null,args)?(int)args[2]:null;
}
void Write(Pawn pawn,string key,int tick)=>write.Invoke(null,new object[]{legacy,key,tick,pawn});
bool Can(Pawn pawn)=>(bool)M(sync,"CanRequest").Invoke(null,new object[]{pawn});
int Now() => (int)M(sync,"Now").Invoke(null,new object[]{(TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager))});
bool Status(Pawn pawn,out string reason)
{
    object[] args={pawn,null};
    bool native=(bool)M(sync,"StatusPrefix").Invoke(null,args);
    reason=(string)args[1];return native;
}
Stubs.Host=true;Stubs.Session=true;
Field(sync,"installed",false);
Check(!Can(p1),"missing scoped hooks cannot silently use a global cooldown in separate play");
Stubs.Active=false;
Check(Can(p1),"explicitly shared play keeps native cooldowns without scoped hooks");
Stubs.Active=true;
Field(sync,"installed",true);
Check(!(bool)M(relay,"Wh40kRequisitionAction").Invoke(null,new object[]{p1,fakeCatalog,0}),
    "an action captured before the request prefix is ready cannot execute");
Field(relay,"requisitionReady",true);
Stubs.Host=false;
Check(!Can(p1)&&Read(p1,"legacy:thing:")==null,"guest awaits host migration and never reads a raw map deadline");
Stubs.Host=true;
Stubs.State=new RequisitionCooldownStore(null);
Stubs.Homes=new int?[]{77,null};
Check(!Can(p1),"missing home clock defers migration");
Stubs.State=store;
Stubs.Homes=new int?[]{77};
var captured=new Dictionary<string,int>(legacy){{"pruned",90},{"expired",77}};
shim.Patch(prune,prefix:new HarmonyMethod(M(sync,"BeforePrune")));
Check(Harmony.GetPatchInfo(prune).Prefixes.Any(x=>x.owner==shim.Id),"pre-prune snapshot hook applies to installed MIM");
try
{
    Scribe.mode=LoadSaveMode.PostLoadInit;
    M(sync,"BeforePrune").Invoke(null,new object[]{captured});
    Check(captured.Count==3&&!Can(p1),"snapshot leaves native dictionary intact and defers migration until load completes");
}
finally { Scribe.mode=LoadSaveMode.Inactive; }
captured.Clear();
Check(Can(p1)&&Read(p1,"legacy:thing:")==1323&&Read(p2,"legacy:thing:")==1323,
    "home behind world preserves 123 ticks for all owners");
Check(Read(p1,"pruned")==1213&&Read(p1,"expired")==null,"pre-prune copy retains map-active entries only");
Stubs.World=1322; Stubs.Homes=new int?[]{9000};
Check(Can(p1)&&Read(p1,"legacy:thing:")==Now()+1,"changing map does not rebase inherited deadline");
Stubs.World++;
Check(Read(p1,"legacy:thing:")==Now(),"legacy wait expires exactly on world deadline");
Stubs.World=1200;
Stubs.State=new RequisitionCooldownStore(null);
Stubs.Homes=new int?[]{180};
Stubs.World=50;
Check(Can(p1)&&Read(p1,"legacy:thing:")==70,"home ahead of world preserves 20 ticks");
Stubs.State=new RequisitionCooldownStore(null);
Stubs.Homes=new int?[]{100,180};
int cap=(int)Math.Ceiling(0.001f*60000f);
Check(Can(p1)&&Read(p1,"legacy:thing:")==50+cap,"ambiguous homes use longest wait capped at one MIM cycle");
Stubs.State=new RequisitionCooldownStore(null);
Stubs.Independent=false;
Check(Can(p1)&&Read(p1,"legacy:thing:")==200,"synchronized clocks keep the native deadline");
Stubs.Independent=true;
Stubs.State=new RequisitionCooldownStore(null);
Stubs.World=int.MaxValue-5;
Stubs.Homes=new int?[]{190,190};
Check(Can(p1)&&Read(p1,"legacy:thing:")==int.MaxValue,"common home clock saturates without integer wrap");
Stubs.World=1200;
Stubs.State=store;
Check(Read(p1,"new:thing:")==null&&Read(p2,"new:thing:")==null,"new requisition initially ready for both");
Write(p1,"new:thing:",500);
Check(Read(p1,"new:thing:")==500&&Read(p3,"new:thing:")==500&&Read(p2,"new:thing:")==null,
    "same colony shares cooldown across pawns/maps, unrelated colony remains ready");
Write(p2,"new:thing:",600);
Check(Read(p1,"new:thing:")==500&&Read(p2,"new:thing:")==600,"same catalogue has distinct deadlines");
Write(p1,"legacy:thing:",700);
Check(Read(p1,"legacy:thing:")==700&&Read(p2,"legacy:thing:")==1323&&legacy.Count==1&&legacy["legacy:thing:"]==200,
    "new scoped writes supersede only that colony's inherited deadline");
Stubs.Host=false;Write(p2,"new:thing:",999);
store.GameComponentTick();
Check(Stubs.SendCalls==0,"guest cannot publish the pending host snapshot");
Check(Can(p1)&&Read(p2,"legacy:thing:")==1323,"guest uses only the replicated world deadline");
Check(Read(p2,"new:thing:")==600&&legacy.Count==1,"client cannot mutate cooldown store or native dictionary");
Check(Now()==1200,"world tick shared across distinct maps");
Check(!Can(unknown)&&!Status(unknown,out var reason)&&!string.IsNullOrEmpty(reason),"unresolved requester cannot open ready status");
Stubs.State=null;
Check(!Can(p1)&&!Status(p1,out _),"missing component fails closed during join");
Stubs.State=store;Stubs.NoRules=true;Stubs.Active=false;
Check(!Can(unknown),"unreceived ownership rules fail closed");
Stubs.NoRules=false;
Check(Can(unknown)&&Read(p1,"new:thing:")==null&&Now()==77,"shared-colony mode retains native behavior");
Write(p1,"shared:thing:",321);Check(legacy["shared:thing:"]==321,"shared mode keeps native cooldown");
Stubs.Session=false;Stubs.Active=true;
Check(Can(unknown)&&Read(p1,"legacy:thing:")==200&&Now()==77,"single-player remains native");
Write(p1,"single:thing:",333);Check(legacy["single:thing:"]==333,"single-player native writes retained");
Stubs.Session=true;Stubs.Host=true;
Check(!(bool)M(relay,"RequisitionRequest_Prefix").Invoke(null,new object[]{null,null,null}),
    "malformed host request cannot reach native action");
Stubs.Host=false;
Check(!(bool)M(relay,"RequisitionRequest_Prefix").Invoke(null,new object[]{null,null,null}),
    "malformed guest request cannot reach native action");
Stubs.Host=true;Stubs.SendResult=false;
store.GameComponentTick();Check(Stubs.SendCalls==1,"host schedules component replication");
Stubs.SendResult=true;
for(int i=0;i<32;i++)store.GameComponentTick();
Check(Stubs.SendCalls==2,"failed immediate publication retries");
for(int i=0;i<32;i++)store.GameComponentTick();
Check(Stubs.SendCalls==2,"successful publication clears pending");
var fixture=Path.Combine(Path.GetTempPath(),"wh40k-cooldowns-"+Guid.NewGuid().ToString("N")+".xml");
try
{
    RequisitionCooldownStore RoundTrip(RequisitionCooldownStore saving)
    {
        Scribe.saver.InitSaving(fixture,"probe");
        Scribe_Deep.Look(ref saving,"store",new object[]{null});
        Scribe.saver.FinalizeSaving();
        RequisitionCooldownStore restored=null;
        Scribe.loader.InitLoading(fixture);
        Scribe_Deep.Look(ref restored,"store",new object[]{null});
        Scribe.loader.FinalizeLoading();
        return restored;
    }
    var restored=RoundTrip(store);
    Stubs.State=restored;
    Stubs.World=1400;
    Stubs.Homes=new int?[]{0};
    Check(Can(p2)&&Read(p2,"legacy:thing:")==1323&&Read(p2,"legacy:thing:")<Now(),
        "reload after expiry does not resurrect or shift inherited cooldown");
    Check(restored!=null&&Read(p1,"new:thing:")==500&&Read(p2,"new:thing:")==600&&Read(p3,"legacy:thing:")==700,
        "real Verse Scribe restores both colony cooldowns");
    Stubs.State=new RequisitionCooldownStore(null);
    Stubs.Homes=new int?[]{150};
    Stubs.State=RoundTrip(Stubs.State);
    Stubs.Homes=new int?[]{0};
    Check(Can(p1)&&Read(p1,"legacy:thing:")==1450,"paused host saves migration before any tick or dialog");
    Stubs.Synced=false;
    Check(!Can(p1),"restored deadlines cannot be compared against an unsynchronized host clock");
    Stubs.State=new RequisitionCooldownStore(null);
    Stubs.Homes=new int?[]{125};
    Check(!Can(p1),"host defers migration until CT world clock is synchronized");
    Stubs.State=RoundTrip(Stubs.State);
    var savedNative=new Dictionary<string,int>(legacy);
    legacy.Clear();
    Stubs.Synced=true;
    Stubs.Homes=new int?[]{null};
    Check(!Can(p1),"saved deferred snapshot still waits for missing map clock");
    Stubs.State=RoundTrip(Stubs.State);
    Stubs.Homes=new int?[]{125};
    Check(Can(p1)&&Read(p1,"legacy:thing:")==1475,"deferred snapshot survives two saves after native pruning");
    Stubs.State=new RequisitionCooldownStore(null);
    M(typeof(RequisitionCooldownStore),"CaptureBeforePrune").Invoke(Stubs.State,new object[]{savedNative});
    Stubs.NoRules=true;
    Stubs.State=RoundTrip(Stubs.State);
    Stubs.NoRules=false;
    Check(Can(p1)&&Read(p1,"legacy:thing:")==1475,"host save before CT rules preserves pre-prune deadline");
    Stubs.NoRules=true;
    Check(!Can(p1),"known pawn and migrated store still require current CT rules");
    Stubs.NoRules=false;
    Stubs.State=new RequisitionCooldownStore(null);
    Stubs.Active=false;
    M(typeof(RequisitionCooldownStore),"CaptureBeforePrune").Invoke(Stubs.State,new object[]{savedNative});
    Stubs.State=RoundTrip(Stubs.State);
    Stubs.Active=true;
    Check(Can(p1)&&Read(p1,"legacy:thing:")==null,"explicit shared play does not archive a stale pre-prune copy");
    Stubs.State=new RequisitionCooldownStore(null);
    Check(Can(p1),"empty migration completes");
    Stubs.State=RoundTrip(Stubs.State);
    foreach(var item in savedNative) legacy.Add(item.Key,item.Value);
    Check(Can(p1)&&Read(p1,"legacy:thing:")==null,"empty migration marker persists and prevents reimport");
    Stubs.Session=false;
    Check(Can(p1)&&Read(p1,"legacy:thing:")==200,"native dictionary still available in solo after reload");
}
finally
{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(fixture))File.Delete(fixture);
}
Console.WriteLine("PASS "+count+" isolated requisition checks; no game launched or live multiplayer claims.");

public static class Stubs
{
    public sealed class RulesState { public bool Active=>Stubs.Active; }
    public static bool Session, Host, NoRules, Active=true,SendResult;
    public static int SendCalls;
    public static RequisitionCooldownStore State;
    public static object Rules()=>NoRules?null:new RulesState();
    public static int World=1200;
    public static int WorldNow()=>World;
    public static bool Independent=true, Synced=true;
    public static int?[] Homes;
    public static object Catalog;
    public static object[] Catalogs()=>new[]{Catalog};
    public static bool HomeTicks(ref IEnumerable<int?> __result){__result=Homes;return false;}
    public static bool Unavailable(ref bool __result){__result=false;return false;}
    public static bool InSession(ref bool __result){__result=Session;return false;}
    public static bool IsHost(ref bool __result){__result=Host;return false;}
    public static bool ThingColony(object __0,ref int __result){__result=(__0 as Pawn)?.thingIDNumber/100??0;return false;}
    public static bool Store(ref RequisitionCooldownStore __result){__result=State;return false;}
    public static bool NativeTick(ref int __result){__result=77;return false;}
    public static bool SendNow(object __0,ref bool __result){SendCalls++;__result=SendResult;return false;}
}
