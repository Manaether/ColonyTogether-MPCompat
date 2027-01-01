using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_SearchAndDestroyFeedback;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

static void Check(bool success,string text)
{
    if(!success)throw new Exception(text);
    Console.WriteLine("OK "+text);
}
MethodInfo M(Type t,string n)=>AccessTools.Method(t,n);
FieldInfo F(Type t,string n)=>AccessTools.Field(t,n);
object Dummy(Type t)=>RuntimeHelpers.GetUninitializedObject(t);

var ws=Environment.GetEnvironmentVariable("RW_WS")??throw new Exception("Set RW_WS");
var sd=Assembly.LoadFrom(Path.Combine(ws,"3232242247/1.7/Assemblies/SearchAndDestroy.dll"));
var storageType=sd.GetType("SearchAndDestroy.Storage.ExtendedDataStorage",true);
var dataType=sd.GetType("SearchAndDestroy.Storage.ExtendedPawnData",true);
var factory=sd.GetType("SearchAndDestroy.Harmony.Pawn_DraftController_GetGizmos",true);
var storeField=F(storageType,"_store"); var enabled=F(dataType,"SD_enabled");
var startup=typeof(Startup);
var h=new Harmony("isolated.searchanddestroy.feedback");
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"Available"),prefix:new HarmonyMethod(typeof(Stubs),"Unavailable"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),prefix:new HarmonyMethod(typeof(Stubs),"InSession"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"IsHost"),prefix:new HarmonyMethod(typeof(Stubs),"IsHost"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"LocalPlayer"),prefix:new HarmonyMethod(typeof(Stubs),"LocalPlayer"));
h.Patch(AccessTools.Method(typeof(Multiplayer),"Player"),prefix:new HarmonyMethod(typeof(Stubs),"Player"));
h.Patch(M(typeof(Multiplayer),"CanControl"),prefix:new HarmonyMethod(typeof(Stubs),"CanControl"));
h.Patch(M(typeof(Multiplayer),"SendNow"),prefix:new HarmonyMethod(typeof(Stubs),"SendNow"));
h.Patch(AccessTools.PropertyGetter(typeof(Current),"Game"),prefix:new HarmonyMethod(typeof(Stubs),"Game"));
h.Patch(M(startup,"CurrentStorage"),prefix:new HarmonyMethod(typeof(Stubs),"Storage"));
h.Patch(M(startup,"SingleSelectedOwner"),prefix:new HarmonyMethod(typeof(Stubs),"SingleOwner"));
h.Patch(AccessTools.Method(typeof(Log),"Message",new[]{typeof(string)}),prefix:new HarmonyMethod(typeof(Stubs),"NoLog"));
var end=AccessTools.Method(typeof(Pawn_JobTracker),"EndCurrentJob",new[]{typeof(JobCondition),typeof(bool),typeof(bool)});
h.Patch(end,prefix:new HarmonyMethod(typeof(Stubs),"EndJob"));
Check(typeof(WorldComponent).IsAssignableFrom(storageType) && storeField.FieldType==typeof(Dictionary<,>).MakeGenericType(typeof(int),dataType),
    "real deep-Scribe native world component structure");
F(startup,"storageType").SetValue(null,storageType); F(startup,"dataType").SetValue(null,dataType);
F(startup,"storeField").SetValue(null,storeField);F(startup,"enabledField").SetValue(null,enabled);
F(startup,"getData").SetValue(null,AccessTools.Method(storageType,"GetExtendedDataFor",new[]{typeof(Pawn)}));
var bindings=(IDictionary)F(startup,"Bindings").GetValue(null);
var methods=new List<(MethodInfo Active,MethodInfo Toggle,FieldInfo Data,FieldInfo Drafter)>();
foreach(string kind in new[]{"Melee","Ranged"})
{
    var b=M(startup,"Resolve").Invoke(null,new object[]{factory,kind,dataType,enabled});
    Check(b!=null,"reviewed "+kind+" actual closure shape and IL");
    var bt=b.GetType();
    var active=(MethodInfo)F(bt,"Active").GetValue(b); var toggle=(MethodInfo)F(bt,"Toggle").GetValue(b);
    bindings.Add(active.DeclaringType,b);
    methods.Add((active,toggle,(FieldInfo)F(bt,"PawnData").GetValue(b),(FieldInfo)F(bt,"Drafter").GetValue(b)));
}

Stubs.StorageObject=(WorldComponent)Dummy(storageType);
var dict=(IDictionary)Activator.CreateInstance(storeField.FieldType);
storeField.SetValue(Stubs.StorageObject,dict);
var pawn=(Pawn)Dummy(typeof(Pawn));pawn.thingIDNumber=41;
var drafter=(Pawn_DraftController)Dummy(typeof(Pawn_DraftController));F(typeof(Pawn_DraftController),"pawn").SetValue(drafter,pawn);
F(typeof(Pawn),"jobs").SetValue(pawn,Dummy(typeof(Pawn_JobTracker)));
var old=Dummy(dataType); enabled.SetValue(old,false); dict[41]=old;
var record=Dummy(dataType); enabled.SetValue(record,true);
var second=Dummy(dataType); enabled.SetValue(second,false); dict[42]=second;
var closures=methods.Select(m=>Dummy(m.Active.DeclaringType)).ToArray();
for(int n=0;n<methods.Count;n++)
{
    methods[n].Data.SetValue(closures[n],old); methods[n].Drafter.SetValue(closures[n],drafter);
}
var melee=methods[0];
var nativeGetter=(Func<bool>)melee.Active.CreateDelegate(typeof(Func<bool>),closures[0]);
Check(!nativeGetter(),"original cached native getter reads first record");
dict[41]=record; // Deep component snapshot replaced the value, not the retained closure.
Check(!nativeGetter() && (bool)enabled.GetValue(record),"reproduced retained button stale after native record replacement");
Stubs.Session=true; Stubs.Host=false; Stubs.GameObject=(Game)Dummy(typeof(Game));
foreach(var method in methods)
{
    h.Patch(method.Active,prefix:new HarmonyMethod(startup,"ActivePrefix"));
    h.Patch(method.Toggle,prefix:new HarmonyMethod(startup,"TogglePrefix"),postfix:new HarmonyMethod(startup,"TogglePostfix"));
}
Check(nativeGetter() && (bool)methods[1].Active.Invoke(closures[1],null),"same previously cached melee/ranged getters now read current record");
Check(!(bool)enabled.GetValue(old) && !(bool)enabled.GetValue(second),"fresh read doesn't mutate old or another pawn record");
var missing=(Pawn)Dummy(typeof(Pawn)); missing.thingIDNumber=99;
var missingDrafter=(Pawn_DraftController)Dummy(typeof(Pawn_DraftController));F(typeof(Pawn_DraftController),"pawn").SetValue(missingDrafter,missing);
var missingClosure=Dummy(melee.Active.DeclaringType); melee.Data.SetValue(missingClosure,old);melee.Drafter.SetValue(missingClosure,missingDrafter);
Check(!(bool)melee.Active.Invoke(missingClosure,null)&&!dict.Contains(99),"absent state stays false without inserting into client world state");
Stubs.Session=false;
Check(!nativeGetter(),"singleplayer retains native getter");
Stubs.Session=true;Stubs.Host=true;
melee.Toggle.Invoke(closures[0],null);
Check(!(bool)enabled.GetValue(record) && !(bool)enabled.GetValue(old) && Stubs.Ends==1,
    "actual native host toggle updates current record and runs original job-end once");
methods[1].Toggle.Invoke(closures[1],null);
Check((bool)enabled.GetValue(record)&&Stubs.Ends==2 && Stubs.Publications.Count==0,
    "two native host toggles preserved and coalesced");
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Stubs.Publications.Count==1 && ReferenceEquals(Stubs.Publications[0],Stubs.StorageObject),"host next update publishes exact native world component once");
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Stubs.Publications.Count==1,"no duplicate world-component publication");
Stubs.Host=false;
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Stubs.Publications.Count==1,"client never publishes WorldComponent");

// Verify display-only native echo path against real CT method metadata and isolated probes.
var ct=Assembly.LoadFrom(Path.Combine(ws,"3825809806/Assemblies/ColonyTogether.Prototype.dll"));
var echo=ct.GetType("ColonyTogether.OrderEcho",true);
var shown=AccessTools.Method(echo,"Shown",new[]{typeof(Command_Toggle)});
var toggled=AccessTools.Method(echo,"Toggled",new[]{typeof(string),typeof(Command)});
var answered=AccessTools.Method(echo,"Answered",new[]{typeof(string),typeof(bool),typeof(long)});
var reset=AccessTools.Method(echo,"Reset",Type.EmptyTypes);
Check(shown.ReturnType==typeof(bool?)&&toggled.ReturnType==typeof(void)&&answered.ReturnType==typeof(void)&&reset.ReturnType==typeof(void),"installed CT native echo contract");
F(startup,"nativeShown").SetValue(null,M(typeof(Stubs),"Shown"));
var ledger=F(startup,"Ledger").GetValue(null); var lt=ledger.GetType();
void Scope(object game,int player,bool client,long time)=>M(lt,"Scope").Invoke(ledger,new object[]{game,player,client,time,2});
void Sent(int p,string id,bool val,long time)=>M(lt,"Sent").Invoke(ledger,new object[]{p,id,val,time});
void Answer(string id,bool accepted,long seq)=>M(lt,"Answer").Invoke(ledger,new object[]{id,accepted,seq});
bool? Shown(int p,bool state)=>(bool?)M(lt,"Shown").Invoke(ledger,new object[]{p,state});
var g=new object();Scope(g,1,true,100);
Sent(41,"a",true,100);Sent(42,"b",false,100);
Check(Shown(41,false)==true&&Shown(42,true)==false,"pending echo isolated by pawn");
Sent(41,"a",false,101);
Check(Shown(41,false)==true,"duplicate native send ID does not flip twice");
Sent(41,"c",false,102);
Answer("a",false,-1);
Check(Shown(41,true)==false,"late rejection cannot clear new click");
Answer("c",true,20);
Check(Shown(41,true)==false && Shown(41,false)==null,"ack waits for real storage");
Answer("b",false,-1);
Check(Shown(42,true)==null,"rejected echo restored");
Sent(41,"d",true,200);Scope(g,1,true,5200);
Check(Shown(41,false)==null,"bounded echo expires");
Sent(41,"e",true,5201);Scope(new object(),1,true,5202);
Check(Shown(41,false)==null,"game scope reset");
Sent(41,"f",true,5203);Scope(null,-1,false,5204);
Check(Shown(41,false)==null,"disconnect reset");

Stubs.Session=true;Stubs.Host=false;Stubs.Control=true;Stubs.Selected=pawn;
var cmd=(Command_Toggle)Dummy(typeof(Command_Toggle));
object[] arguments={"native-id",cmd,null};
M(startup,"EchoSentPrefix").Invoke(null,arguments);
M(startup,"EchoSentPostfix").Invoke(null,new[]{arguments[2]});
object[] display={cmd,(bool?)null};
M(startup,"EchoShownPostfix").Invoke(null,display);
Check((bool?)display[1]==false && (bool)enabled.GetValue(record),"existing native send yields immediate display without mutating actual component");
Stubs.Selected=null;
display=new object[]{cmd,(bool?)null};
M(startup,"EchoShownPostfix").Invoke(null,display);
Check(display[1]==null,"non-single selection retains original CT echo");
Stubs.Selected=pawn;Stubs.Control=false;
display=new object[]{cmd,(bool?)null};
M(startup,"EchoShownPostfix").Invoke(null,display);
Check(display[1]==null,"no display override for uncontrolled pawn");
Stubs.Control=true;
M(startup,"EchoAnsweredPostfix").Invoke(null,new object[]{"native-id",false,-1L});
display=new object[]{cmd,(bool?)null};
M(startup,"EchoShownPostfix").Invoke(null,display);
Check(display[1]==null,"native rejected action clears own display override");

// Patch shape accepted by Harmony; never invoke CT's native network/simulation in probe.
h.Patch(shown,postfix:new HarmonyMethod(startup,"EchoShownPostfix"));
h.Patch(toggled,prefix:new HarmonyMethod(startup,"EchoSentPrefix"),postfix:new HarmonyMethod(startup,"EchoSentPostfix"));
h.Patch(answered,postfix:new HarmonyMethod(startup,"EchoAnsweredPostfix"));
h.Patch(reset,postfix:new HarmonyMethod(startup,"EchoResetPostfix"));
var update=AccessTools.Method(typeof(Game),"UpdatePlay",Type.EmptyTypes);
h.Patch(update,postfix:new HarmonyMethod(startup,"UpdatePostfix"));
Check(new[]{shown,toggled,answered,reset,update}.All(m=>Harmony.GetPatchInfo(m).Owners.Contains(h.Id)),"Harmony accepted native CT echo and host update hooks");
void SimulatePending(string token)
{
    object[] args={token,cmd,null};
    M(startup,"EchoSentPrefix").Invoke(null,args);
    M(startup,"EchoSentPostfix").Invoke(null,new[]{args[2]});
}
SimulatePending("before-swap");
Check(Shown(41,true)==false,"the controller sees the pending echo");
Stubs.Colony=3;
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Shown(41,true)==null,"same-slot colony switch discards the old pawn echo");
SimulatePending("after-swap");
M(startup,"EchoAnsweredPostfix").Invoke(null,new object[]{"before-swap",false,-1L});
Check(Shown(41,true)==false,"a delayed refusal cannot erase the new colony echo");
Stubs.Spectator=true;
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Shown(41,true)==null,"spectator transition clears pending feedback");
h.UnpatchAll(h.Id);
Console.WriteLine("All Search and Destroy Feedback tests passed.");

static class Stubs
{
    internal static bool Session,Host,Control;
    internal static Game GameObject;
    internal static WorldComponent StorageObject;
    internal static Pawn Selected;
    internal static int Ends;
    internal static List<object> Publications=new();
    public static bool Unavailable(ref bool __result){__result=false;return false;}
    public static bool InSession(ref bool __result){__result=Session;return false;}
    public static bool IsHost(ref bool __result){__result=Host;return false;}
    internal static int Colony=2;
    internal static bool Spectator;
    public static bool Player(int __0,ref MpPlayer __result)
    {
        __result=(MpPlayer)Activator.CreateInstance(typeof(MpPlayer),BindingFlags.Instance|BindingFlags.NonPublic,
            null,new object[]{__0,"Guest",0,false,Spectator,true,Colony},null);
        return false;
    }
    public static bool LocalPlayer(ref int __result){__result=7;return false;}
    public static bool CanControl(ref bool __result){__result=Control;return false;}
    public static bool Game(ref Game __result){__result=GameObject;return false;}
    public static bool Storage(ref WorldComponent __result){__result=StorageObject;return false;}
    public static bool SingleOwner(ref Pawn __result){__result=Selected;return false;}
    public static bool SendNow(object __0,ref bool __result){Publications.Add(__0);__result=true;return false;}
    public static bool EndJob(){Ends++;return false;}
    public static bool NoLog()=>false;
    public static bool? Shown(Command_Toggle cmd)=>null;
}
