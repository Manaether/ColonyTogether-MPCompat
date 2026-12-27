using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_RimCitiesQuestContext;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

static void Check(bool success, string label)
{
    if (!success) throw new Exception(label);
    Console.WriteLine("OK " + label);
}
static MethodInfo M(Type type, string name) => AccessTools.Method(type, name);
static FieldInfo F(Type type, string name) => AccessTools.Field(type, name);
static T Dummy<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
static object DummyType(Type type) => RuntimeHelpers.GetUninitializedObject(type);
var gamePath = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var workshop = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
var native = Assembly.LoadFrom(Path.Combine(gamePath, "Mods/RimCities_1775170117/1.7/Assemblies/RimCities.dll"));
var ct = Assembly.LoadFrom(Path.Combine(workshop, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
var workerType = native.GetType("Cities.IncidentWorker_Quest", true);
var questType = native.GetType("Cities.Quest", true);
Stubs.NativeQuest = native.GetType("Cities.Quest_Assassinate", true);
Stubs.QuestField = F(workerType, "quest");
Stubs.HomeField = F(questType, "home");
var worldField = F(workerType.BaseType, "lastWorld");
var cache = M(workerType.BaseType, "UpdateCache");
var homeMethod = M(questType, "UpdateHome");
Stubs.HomeMethod = homeMethod;
var startup = typeof(Startup);
var h = new Harmony("isolated.rimcities.questcontext");
void Stub(MethodBase method, string prefix) => h.Patch(method, prefix: new HarmonyMethod(typeof(Stubs), prefix) { priority = Priority.First });
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), "Available"), "Unavailable");
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), "InSession"), "SessionValue");
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), "IsHost"), "HostValue");
Stub(AccessTools.PropertyGetter(typeof(Find), "World"), "GetWorld");
Stub(AccessTools.PropertyGetter(typeof(Find), "TickManager"), "GetTick");
Stub(AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"), "GetTicks");
Stub(AccessTools.PropertyGetter(typeof(Find), "Maps"), "GetMaps");
Stub(AccessTools.PropertyGetter(typeof(Map), "Disposed"), "Disposed");
Stub(AccessTools.PropertyGetter(typeof(Map), "ParentFaction"), "ParentFaction");
Stub(AccessTools.PropertyGetter(typeof(Faction), "OfPlayerSilentFail"), "OfPlayer");
Stub(M(workerType, "CheckIncident"), "CheckIncident");
Stubs.World = Dummy<World>();
Stubs.Tick = Dummy<TickManager>();
var a = Dummy<Faction>(); a.def = new FactionDef { isPlayer = true };
var b = Dummy<Faction>(); b.def = new FactionDef { isPlayer = true };
var npc = Dummy<Faction>(); npc.def = new FactionDef { isPlayer = false };
var ma = Dummy<Map>(); ma.uniqueID = 41;
var mb = Dummy<Map>(); mb.uniqueID = 42;
var mc = Dummy<Map>(); mc.uniqueID = 43;
var foreign = Dummy<Map>(); foreign.uniqueID = 44;
Stubs.Maps = new List<Map> { mb, foreign, ma, mc };
Stubs.Owners[ma] = a; Stubs.Owners[mb] = b; Stubs.Owners[mc] = b; Stubs.Owners[foreign] = npc;
Stubs.Counts[ma] = 2; Stubs.Counts[mb] = 4; Stubs.Counts[mc] = 2; Stubs.Counts[foreign] = 100;
Stubs.Owner = a; Stubs.Map = ma;
var wa = DummyType(workerType);
var pa = new IncidentParms { target = ma };
var pb = new IncidentParms { target = mb };
cache.Invoke(wa, new object[] { pa });
var oldQuest = Stubs.QuestField.GetValue(wa);
Stubs.Owner = b; Stubs.Map = mb;
cache.Invoke(wa, new object[] { pb });
Check(Stubs.Checks == 1 && ReferenceEquals(oldQuest, Stubs.QuestField.GetValue(wa)), "reproduced native same-tick cached quest crossing two colonies");
Check((bool)M(startup, "Bind").Invoke(null, null), "bound actual RimCities and ColonyTogether private fields and getters");
F(startup,"activeGetter").SetValue(null, M(typeof(Stubs),"Active"));
F(startup,"incidentColonyGetter").SetValue(null, M(typeof(Stubs),"ScopedOwner"));
F(startup,"incidentMapGetter").SetValue(null, M(typeof(Stubs),"ScopedMap"));
Stub(M(startup,"OwnCapable"),"OwnCapable");
h.Patch(cache, prefix:new HarmonyMethod(startup,"CachePrefix"), finalizer:new HarmonyMethod(startup,"Release"));
h.Patch(homeMethod, prefix:new HarmonyMethod(startup,"HomePrefix"));
Stubs.WithHook = true;
wa = DummyType(workerType); Stubs.Checks = 0;
Stubs.Owner = a; Stubs.Map = ma; Stubs.Session = true; Stubs.Host = true;
cache.Invoke(wa,new object[]{pa});
var qa = Stubs.QuestField.GetValue(wa);
Check(Stubs.Checks==1 && ReferenceEquals(Stubs.HomeField.GetValue(qa),ma),"native cache generated colony A candidate with exact home");
cache.Invoke(wa,new object[]{pa});
Check(Stubs.Checks==1,"native same-colony same-tick cache retained");
Stubs.Owner=b; Stubs.Map=mb;
cache.Invoke(wa,new object[]{pb});
var qb=Stubs.QuestField.GetValue(wa);
Check(Stubs.Checks==2 && !ReferenceEquals(qa,qb) && ReferenceEquals(Stubs.HomeField.GetValue(qb),mb),"same tick colony B gets own new candidate");
Check(ReferenceEquals(Stubs.HomeField.GetValue(qa),ma),"previous native quest object not mutated");
Stubs.Map=mc; var pc=new IncidentParms{target=mc};
cache.Invoke(wa,new object[]{pc});
Check(Stubs.Checks==3 && ReferenceEquals(Stubs.HomeField.GetValue(Stubs.QuestField.GetValue(wa)),mc),"different map within same colony invalidates candidate");
Stubs.Map=null;
var pw=new IncidentParms{target=Stubs.World};
cache.Invoke(wa,new object[]{pw});
Check(Stubs.Checks==4 && ReferenceEquals(Stubs.HomeField.GetValue(Stubs.QuestField.GetValue(wa)),mb),"world target uses largest own eligible home not foreign/current map");
cache.Invoke(wa,new object[]{pa});
Check(Stubs.Checks==4 && Stubs.QuestField.GetValue(wa)==null,"foreign explicit map refused without native quest generation");
Stubs.Owner=b; Stubs.Map=ma; // CT explicit shared map scope, acting faction differs from parent.
Stubs.Counts[ma]=2;
cache.Invoke(wa,new object[]{pa});
Check(Stubs.Checks==5 && ReferenceEquals(Stubs.HomeField.GetValue(Stubs.QuestField.GetValue(wa)),ma),"native explicit shared-map scope preserved");
Stubs.Host=false; Stubs.Map=mb;
cache.Invoke(wa,new object[]{pb});
Check(Stubs.Checks==5,"guest cannot execute native generation");
Stubs.Host=true; Stubs.Counts[mb]=0;
cache.Invoke(wa,new object[]{pb});
Check(Stubs.Checks==5,"missing capable colonist refuses candidate");
Stubs.Counts[mb]=2; Stubs.Map=mb;
Stubs.Throw=true;
try {cache.Invoke(wa,new object[]{pb}); throw new Exception("expected native exception");}
catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){}
Stubs.Throw=false;
int afterFailure=Stubs.Checks;
cache.Invoke(wa,new object[]{pb});
Check(Stubs.Checks==afterFailure+1,"failed native cache retried successfully in same tick" );
Check(F(startup,"current").GetValue(null)==null,"scope released after native exception");
Stubs.World=Dummy<World>();
cache.Invoke(wa,new object[]{pb});
Check(ReferenceEquals(worldField.GetValue(wa),Stubs.World),"new world refreshes same incident worker");
var nativeStart=M(workerType,"StartIncident");
h.Patch(nativeStart,prefix:new HarmonyMethod(startup,"BoolPrefix") { priority=Priority.First },finalizer:new HarmonyMethod(startup,"Release"));
h.Patch(nativeStart,prefix:new HarmonyMethod(typeof(Stubs),"StartIncident") { priority=Priority.Last });
Stubs.Owner=b; Stubs.Map=mb; Stubs.Host=false;
Check(!(bool)nativeStart.Invoke(wa,new object[]{pb}) && Stubs.Starts==0,"guest direct StartIncident suppressed by actual boolean prefix");
Stubs.Host=true;
Check(!(bool)nativeStart.Invoke(wa,new object[]{pa}) && Stubs.Starts==0,"foreign direct StartIncident suppressed");
Check((bool)nativeStart.Invoke(wa,new object[]{pb}) && Stubs.Starts==1,"authorized host direct StartIncident reaches native continuation stub");
Stubs.Session=false; Stubs.WithHook=false; Stubs.Checks=0;
wa=DummyType(workerType);
cache.Invoke(wa,new object[]{pb});cache.Invoke(wa,new object[]{pa});
Check(Stubs.Checks==1,"singleplayer original cache left untouched");

static class Stubs
{
    internal static Type NativeQuest;
    internal static FieldInfo QuestField,HomeField;
    internal static MethodInfo HomeMethod;
    internal static World World;
    internal static TickManager Tick;
    internal static Faction Owner;
    internal static Map Map;
    internal static List<Map> Maps;
    internal static Dictionary<Map,Faction> Owners=new();
    internal static Dictionary<Map,int> Counts=new();
    internal static int Checks, Starts;
    internal static bool Session, Host, WithHook, Throw;
    public static bool Active()=>true;
    public static Faction ScopedOwner()=>Owner;
    public static Map ScopedMap()=>Map;
    public static bool Unavailable(ref bool __result){__result=false;return false;}
    public static bool SessionValue(ref bool __result){__result=Session;return false;}
    public static bool HostValue(ref bool __result){__result=Host;return false;}
    public static bool GetWorld(ref World __result){__result=World;return false;}
    public static bool GetTick(ref TickManager __result){__result=Tick;return false;}
    public static bool GetTicks(ref int __result){__result=777;return false;}
    public static bool GetMaps(ref List<Map> __result){__result=Maps;return false;}
    public static bool Disposed(ref bool __result){__result=false;return false;}
    public static bool ParentFaction(Map __instance,ref Faction __result){__result=Owners.GetValueOrDefault(__instance);return false;}
    public static bool OfPlayer(ref Faction __result){__result=Owner;return false;}
    public static bool OwnCapable(Map map,ref int __result){__result=Counts.GetValueOrDefault(map);return false;}
    public static bool StartIncident(ref bool __result){Starts++; __result=true; return false;}
    public static bool CheckIncident(object __instance, ref bool __result)
    {
        if(Throw) throw new InvalidOperationException("test failure");
        Checks++;
        var quest=RuntimeHelpers.GetUninitializedObject(NativeQuest);
        QuestField.SetValue(__instance,quest);
        if(WithHook) HomeMethod.Invoke(quest,null);
        else HomeField.SetValue(quest,Map);
        __result=true; return false;
    }
}


