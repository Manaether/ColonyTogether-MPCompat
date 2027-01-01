using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_LfsPlayerPreferences; using MPCompat_LfsColonistPortrait;
using RimWorld;
using Verse;
using RimworldMultiplayer.Api;
using System.Text.Json;

void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("OK "+name);}
void Reject(Action a,string name){try{a();throw new Exception("Allowed "+name);}catch(InvalidOperationException){Console.WriteLine("OK rejects "+name);}}
var rw=Environment.GetEnvironmentVariable("RW_GAME")??throw new Exception("RW_GAME required");
var ws=Environment.GetEnvironmentVariable("RW_WS")??throw new Exception("RW_WS required");
var repo=Environment.GetEnvironmentVariable("RW_REPO")??throw new Exception("RW_REPO required");
AssemblyLoadContext.Default.Resolving+=(ctx,n)=>File.Exists(Path.Combine(rw,n.Name+".dll"))?ctx.LoadFromAssemblyPath(Path.Combine(rw,n.Name+".dll")):null;
var h=new Harmony("isolated.player-preference-probe");
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),prefix:new HarmonyMethod(typeof(Stub),"Session"));
foreach(var prop in new[]{"Available","IsHost"})
    h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),prop),prefix:new HarmonyMethod(AccessTools.Method(typeof(Stub),"Offline")));
h.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(AccessTools.Method(typeof(Stub),"Offline"))); var store=new PlayerPreferenceStore(null!);
string a=PreferenceCodec.Validate("favorites","[\"wall\",\"door\"]"),b=PreferenceCodec.Validate("favorites","[\"crop\"]");
store.Store("userA","favorites",a);store.Store("userB","favorites",b);
Check(store.Read("userA","favorites")==a&&store.Read("userB","favorites")==b&&store.Read("userA","schedule")==null,"two players and independent preference kinds");
Reject(()=>PreferenceCodec.Validate("favorites","[\"a\",\"a\"]"),"duplicate favorites");
var day=new TemplateListData{Next=2,Templates=new(){new(){Id="own:1",Label="Nuit",Hours=Enumerable.Repeat("Sleep",24).ToList()}}};
string payload=PreferenceCodec.Validate("schedule",JsonSerializer.Serialize(day));
Check(JsonSerializer.Deserialize<TemplateListData>(payload)!.Templates[0].Hours.Count==24,"schedule round-trip");
day.Templates[0].Hours.RemoveAt(0);Reject(()=>PreferenceCodec.Validate("schedule",JsonSerializer.Serialize(day)),"23-hour template");
var work=new TemplateListData{Next=11,Templates=new(){new(){Id="own:10",Label="Doctor",Scale=9,Work=new(){{"Doctor",1},{"Cooking",0}}}}};
Check(JsonSerializer.Deserialize<TemplateListData>(PreferenceCodec.Validate("work",JsonSerializer.Serialize(work)))!.Templates[0].Work["Doctor"]==1,"work round-trip");
work.Templates[0].Work["Doctor"]=100;Reject(()=>PreferenceCodec.Validate("work",JsonSerializer.Serialize(work)),"out-of-range priority");
var roles=PreferenceCodec.Validate("roles","{\"Thing_Human123\":[\"own:1\",\"def:Doctor\"]}");
store.Store("userB","roles",roles);Check(store.Read("userA","roles")==null&&store.Read("userB","roles")==roles,"role UI assignments player-private");
var surrogate=new string('x',6999)+"😀"+new string('y',14000);
var chunks=PreferenceCodec.Pack(surrogate);Check(chunks.All(s=>s.Length<=7000&&!char.IsHighSurrogate(s[^1]))&&PreferenceCodec.Unpack(chunks)==surrogate,"chunked transport with Unicode");
Reject(()=>PreferenceCodec.Pack(new string('x',28001)),"oversize preference");

Assembly Load(string file)=>Assembly.LoadFrom(Path.Combine(ws,file));
Load("3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll");
var ao=Load("3830054994/Versions/1.7/Assemblies/UIRethemedArchitect.dll");
var so=Load("3844746798/Versions/1.7/Assemblies/UIRethemedSchedule.dll");
var wo=Load("3835296643/Versions/1.7/Assemblies/UIRethemedWork.dll");
var po=Load("3847790828/Versions/1.7/Assemblies/UIRethemedColonistPortrait.dll");
Type Native(Assembly asm,string area,string type)=>asm.GetType("UIRethemed."+area+"."+type,true)!;
var st=typeof(MPCompat_LfsPlayerPreferences.Startup);
foreach(var (assembly,area,settingsOwner,fields,owner,mutators) in new[]{
    (ao,"Architect","UIRethemedArchitectSettings",new[]{"favourites"},"ArchitectFilter",new[]{"ToggleFavourite","MoveFavourite"}),
    (so,"Schedule","UIRethemedScheduleSettings",new[]{"templateList","nextTemplate"},"Templates",new[]{"Save","Remove","SetHidden"}),
    (wo,"Work","UIRethemedWorkSettings",new[]{"templateList","nextTemplate"},"Templates",new[]{"Save","Remove","SetHidden"})
}){
    var settings=Native(assembly,area,settingsOwner);
    Check(fields.All(f=>AccessTools.Field(settings,f)!=null)&&AccessTools.Field(Native(assembly,area,"UIRethemed"+area+"Mod"),"Settings")!=null,area+" field bindings");
    var t=Native(assembly,area,owner);
    Check(AccessTools.Method(t,"SetDirty")!=null,area+" cache reset");
    foreach(var n in mutators){
        var m=AccessTools.Method(t,n);Check(m!=null,area+"."+n+" binding");
        h.Patch(m,prefix:new HarmonyMethod(st,"MutationBegin"),postfix:new HarmonyMethod(st,"MutationEnd"),finalizer:new HarmonyMethod(st,"MutationFinally"));
    }
}
h.Patch(AccessTools.Method(Native(so,"Schedule","Templates"),"Give"),prefix:new HarmonyMethod(st,"GiveSchedulePrefix"));
Check(AccessTools.Method(Native(so,"Schedule","ScheduleEdits"),"GiveDay",new[]{typeof(IList<Pawn>),typeof(TimeAssignmentDef[])})!=null,"native schedule application contract");
var wr=Native(wo,"Work","WorkRoles");var role=Native(wo,"Work","Roles");
foreach(var (name,prefix,types) in new[]{("RolesOf","RolesOfPrefix",new[]{typeof(Pawn)}),("SetRoles","SetRolesPrefix",new[]{typeof(Pawn),typeof(IEnumerable<string>)}),("Forget","ForgetPrefix",new[]{typeof(string)})})
    h.Patch(AccessTools.Method(wr,name,types),prefix:new HarmonyMethod(st,prefix));
foreach(string name in new[]{"Apply","ApplySet","Reapply","Clear"})h.Patch(AccessTools.Method(role,name),prefix:new HarmonyMethod(st,"ApplyRolePrefix"));
Check(AccessTools.Method(Native(wo,"Work","UndoHistory"),"NoteRoles",new[]{typeof(Pawn),typeof(string[])})!=null,"work role mutation, undo and application hooks");

var ct=Load("3825809806/Assemblies/ColonyTogether.Prototype.dll").GetType("ColonyTogether.ModActionValues",true)!;
var encode=AccessTools.Method(ct,"Encode");var decode=AccessTools.Method(ct,"Decode");
string[] RoundTrip(string[] data)=>(string[])decode.Invoke(null,new object[]{encode.Invoke(null,new object[]{data,typeof(string[]),0})!,typeof(string[]),0})!;
Check(RoundTrip(chunks).SequenceEqual(chunks)&&RoundTrip(Array.Empty<string>()).Length==0,"actual CT wire codec for chunked profile and missing profile");

// Use the installed LFS UI and CT settings comparison code, never the player's config.
var arch=Native(ao,"Architect","ArchitectFilter");
var editor=Native(ao,"Architect","FavouritesEditor");
var archMod=Native(ao,"Architect","UIRethemedArchitectMod");
var archSettings=Activator.CreateInstance(Native(ao,"Architect","UIRethemedArchitectSettings"))!;
var favField=AccessTools.Field(archSettings.GetType(),"favourites");
AccessTools.Field(archMod,"Settings").SetValue(null,archSettings);
var hostList=new List<string>{"host-a","host-b"};
favField.SetValue(archSettings,hostList);
var wheelType=st.Assembly.GetType("MPCompat_LfsPlayerPreferences.ArchitectWheel",true)!;
object? Wheel(string name,params object?[] args)=>AccessTools.Method(wheelType,name).Invoke(null,args);
h.Patch(AccessTools.Method(typeof(ModSettings),"Write",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(Stub),"SkipWrite"));
var targets=(MethodInfo[])Wheel("Install",h,favField)!;
var compare=AccessTools.Method(ct.Assembly.GetType("ColonyTogether.ModSettingsSelfChanging",true)!,"Without");
var personal=(string[])AccessTools.Field(wheelType,"PersonalPaths").GetValue(null)!;
var stripped=(string)compare.Invoke(null,new object[]{"<SettingsBlock><ModSettings><favourites><li>abc</li></favourites><favouritesDial>True</favouritesDial></ModSettings></SettingsBlock>",personal})!;
Check(!stripped.Contains("abc")&&stripped.Contains("favouritesDial"),"wheel entries excluded from CT comparison, dial switch retained");
List<string> UiList()=>(List<string>)AccessTools.PropertyGetter(editor,"Favourites").Invoke(null,null)!;
HashSet<string> Membership(){
    AccessTools.Method(arch,"SyncFavourites").Invoke(null,null);
    return (HashSet<string>)AccessTools.Field(arch,"favourites").GetValue(null)!;
}
Check(ReferenceEquals(UiList(),hostList)&&Membership().SetEquals(hostList),"solo wheel uses native settings");
Stub.Connected=true;
Check(UiList().Count==0,"wheel pending fetch hides profile");
Wheel("Restore",new object?[]{null});
Check((string)Wheel("Capture")! == "[]"&&UiList().Count==0,"new player wheel never imports shared settings");
Wheel("Restore",a);
Check(UiList().SequenceEqual(new[]{"wall","door"})&&Membership().SetEquals(UiList()),"wheel restores personal order and same-size cache");
favField.SetValue(archSettings,new List<string>{"shared-x","shared-y"});
Check((string)Wheel("Capture")! == a&&UiList().SequenceEqual(new[]{"wall","door"}),"CT live XML replacement cannot change or upload wheel");
AccessTools.Method(editor,"Place").Invoke(null,new object[]{"wall",-1});
Check((string)Wheel("Capture")! == "[\"door\",\"wall\"]","wheel editor drag persists separately");
var clearWheel=targets.Single(m=>m.DeclaringType!.DeclaringType?.Name=="SettingsPage");
clearWheel.Invoke(clearWheel.IsStatic?null:Activator.CreateInstance(clearWheel.DeclaringType!,true),null);
Check((string)Wheel("Capture")! == "[]"&&((List<string>)favField.GetValue(archSettings)!).Count==2,"wheel clear leaves shared XML alone");
Wheel("Reset");
Wheel("Restore",b);
Check(UiList().SequenceEqual(new[]{"crop"})&&Membership().SetEquals(UiList()),"second player wheel independent");
Stub.Connected=false;
Check(ReferenceEquals(UiList(),favField.GetValue(archSettings))&&Membership().SetEquals(UiList()),"disconnected wheel returns to native settings");

// Exercise Startup's guest fetch/flush callbacks against a separate in-memory host.
// Deferring the reply lets a new connection start before the old one completes.
h.Patch(AccessTools.PropertyGetter(st,"Personal"),prefix:new HarmonyMethod(typeof(Stub),"Session"));
h.Patch(AccessTools.PropertyGetter(st,"Store"),prefix:new HarmonyMethod(typeof(Stub),"GetHost"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"LocalPlayer"),prefix:new HarmonyMethod(typeof(Stub),"Actor"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"CurrentPlayer"),prefix:new HarmonyMethod(typeof(Stub),"Actor"));
h.Patch(AccessTools.Method(typeof(Multiplayer),"PlayerKey"),prefix:new HarmonyMethod(typeof(Stub),"GetKey"));
h.Patch(AccessTools.Method(typeof(Multiplayer),"RequestAction"),prefix:new HarmonyMethod(typeof(Stub),"Request"));
foreach(var m in targets)
    h.Patch(m,prefix:new HarmonyMethod(st,"MutationBegin"),postfix:new HarmonyMethod(st,"MutationEnd"),finalizer:new HarmonyMethod(st,"MutationFinally"));
var binds=(System.Collections.IDictionary)AccessTools.Field(st,"bindings").GetValue(null)!;
binds.Add("favorites",Activator.CreateInstance(st.GetNestedType("Binding",BindingFlags.NonPublic)!,true));
void StepWheel(){
    AccessTools.Field(st,"nextPoll").SetValue(null,0L);
    AccessTools.Method(st,"Tick").Invoke(null,null);
}
var originalGame=Current.Game;
try{
    Current.Game=(Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
    Stub.Connected=true;
    Stub.Host.Store("first","favorites",a);
    Stub.Host.Store("second","favorites",b);
    Stub.Key="first";StepWheel();
    var late=Stub.Reply!;
    Stub.Key="second";StepWheel();Stub.Reply!();late();
    Check(UiList().SequenceEqual(new[]{"crop"})&&Stub.Writes==0,"wheel ignores previous player's late fetch");
    Stub.Key="new";StepWheel();Stub.Reply!();StepWheel();
    Check(UiList().Count==0&&Stub.Writes==0,"no wheel write on missing player or poll");
    Stub.Key="first";StepWheel();Stub.Reply!();
    favField.SetValue(archSettings,new List<string>{"from-profile"});
    StepWheel();
    Check(Stub.Writes==0&&UiList().SequenceEqual(new[]{"wall","door"}),"profile replacement and poll leave host wheel intact");
    AccessTools.Method(editor,"Place").Invoke(null,new object[]{"wall",-1});
    Check(Stub.Writes==1&&Stub.Host.Read("first","favorites")=="[\"door\",\"wall\"]","drag writes only to authenticated wheel");
    Stub.Connected=false;StepWheel();Stub.Connected=true;StepWheel();Stub.Reply!();
    Check(UiList().SequenceEqual(new[]{"door","wall"})&&Stub.Host.Read("second","favorites")==b,"wheel reconnect restores host order without affecting peer");
    clearWheel.Invoke(clearWheel.IsStatic?null:Activator.CreateInstance(clearWheel.DeclaringType!,true),null);
    Check(Stub.Writes==2&&Stub.Host.Read("first","favorites")=="[]","explicit wheel clear is persisted");
    var entryType=Native(ao,"Architect","Entry");
    var entry=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(entryType);
    AccessTools.Field(entryType,"key").SetValue(entry,"bed");
    AccessTools.Method(arch,"ToggleFavourite").Invoke(null,new[]{entry});
    Check(Stub.Writes==3&&Stub.Host.Read("first","favorites")=="[\"bed\"]"&&Membership().SetEquals(new[]{"bed"}),"star toggle updates authenticated wheel and cache");
}finally{
    Stub.Connected=false;StepWheel();binds.Clear();Current.Game=originalGame;
}

var ga=Load("3864299640/Versions/1.7/Assemblies/UIRethemedGizmos.dll");
var layoutType=typeof(PlayerPreferenceStore).Assembly.GetType("MPCompat_LfsPlayerPreferences.ColonyGizmos");
Check(layoutType!=null,"colony gizmo sync installed");
var gx=layoutType!;
object? CallG(string method,params object?[] args)=>AccessTools.Method(gx,method).Invoke(null,args);
var nativeSettings=Activator.CreateInstance(Native(ga,"Gizmos","UIRethemedGizmosSettings"))!;
var pawnBars=Activator.CreateInstance(Native(ga,"Gizmos","PawnBars"),new object?[]{null})!;
object Field(object x,string n)=>AccessTools.Field(x.GetType(),n).GetValue(x)!;
var bar=Field(nativeSettings,"defaultBar");
object Add(object to,string n,bool cluster)=>AccessTools.Method(to.GetType(),"AddFolder",new[]{typeof(string),typeof(bool)}).Invoke(to,new object[]{n,cluster})!;
var f0=Add(bar,"École 🪄",false);
var f1=Add(bar,"Fire",true);
AccessTools.Field(f1.GetType(),"parent").SetValue(f1,Field(f0,"id"));
((List<string>)Field(f1,"keys")).Add("Mana:Fire");
((List<string>)Field(f1,"labels")).Add("Flame");
((List<string>)Field(f0,"copies")).Add("Mana:Fire");
((List<string>)Field(bar,"hiddenKeys")).Add("Attack");
((List<string>)Field(bar,"gizmoOrder")).AddRange(new[]{"Folder_2","Folder_1"});
Add(Field(nativeSettings,"multiBar"),"Group",false);
((System.Collections.IDictionary)Field(pawnBars,"bars")).Add("Human123",bar);
((List<string>)Field(pawnBars,"customOn")).Add("Human123");
CallG("Bind",ga);
CallG("Hooks",h);
var roster=typeof(MpPlayer).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).Single();
MpPlayer Controller(bool spectator=false,bool connected=true)=>(MpPlayer)roster.Invoke(new object[]{7,"Controller",0,false,spectator,connected,3});
Check((int)CallG("Authorize",Controller(),3)! ==3,"host roster selects the colony");
foreach(var actor in new[]{(Controller(),4),(Controller(true),3),(Controller(false,false),3)})
{
    try{CallG("Authorize",actor.Item1,actor.Item2);throw new Exception("allowed unauthorized colony access");}
    catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){Check(true,"reject foreign colony, spectator or disconnected player");}
}
var paths=(string[])AccessTools.Field(gx,"PersonalPaths").GetValue(null)!;
var without=AccessTools.Method(ct.Assembly.GetType("ColonyTogether.ModSettingsSelfChanging",true)!,"Without");
var filtered=(string)without.Invoke(null,new object[]{"<SettingsBlock><ModSettings><folders><li>abc</li></folders><gizmoOrder/><multiBar/><nextFolder>3</nextFolder><layout>True</layout></ModSettings></SettingsBlock>",paths})!;
Check(!filtered.Contains("folders")&&!filtered.Contains("multiBar")&&!filtered.Contains("nextFolder")&&!filtered.Contains("gizmoOrder")&&filtered.Contains("layout"),"CT excludes layout data from settings comparisons and retains unrelated fields");
MpPlayer Peer(int slot,int group=3,bool spectator=false,bool connected=true)=>
    (MpPlayer)roster.Invoke(new object[]{slot,"Peer",0,false,spectator,connected,group});
Stub.Roster=new[]{Controller(),Peer(8),Peer(9,4),Peer(10,3,true),Peer(11,connected:false),Peer(12),Peer(-1)};
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"Players"),prefix:new HarmonyMethod(typeof(Stub),"Players"));
h.Patch(AccessTools.Method(typeof(Multiplayer),"Player"),prefix:new HarmonyMethod(typeof(Stub),"Player"));
h.Patch(AccessTools.Method(typeof(Multiplayer),"SendToPlayer"),prefix:new HarmonyMethod(typeof(Stub),"Send"));
var packed=(string)CallG("Encode",nativeSettings,pawnBars)!;
var wire=PreferenceCodec.Unpack(RoundTrip(PreferenceCodec.Pack(packed)));
store.Store("colony:3","gizmos.v1","1:"+wire);
string Exchange(int colony,string id,int rev=-1,string payload="")=>
    (string)CallG("Exchange",store,colony,id,rev,payload)!;
var answer=Exchange(3,"default");
Check(answer.StartsWith("1:") && answer.Length<packed.Length,"first read only includes default bar");
Check(Exchange(4,"default")=="0:","new colony does not inherit local settings");
Check(Exchange(3,"default",0,"bogus")==answer,"stale empty client cannot erase colony layout");
var emptySettings=Activator.CreateInstance(nativeSettings.GetType())!;
var emptyPawns=Activator.CreateInstance(pawnBars.GetType(),new object?[]{null})!;
CallG("Restore",emptySettings,emptyPawns,wire);
Check((string)CallG("Encode",emptySettings,emptyPawns)! ==packed,"settings replacement restores nested clusters, order, copies, hidden, multi and pawn bars");
Check(((HashSet<string>)Field(emptyPawns,"onSet")).Contains("Human123"),"custom pawn enabled after load");
try{Exchange(3,"default",1,"not a layout");throw new Exception("accepted malformed data");}catch(TargetInvocationException ex) when(ex.InnerException!=null){Check(Exchange(3,"default")==answer,"malformed write leaves record intact");}
// Simulate a fresh guest, followed by CT reading and writing its replacement SettingsBlock.
var sessionField=AccessTools.Field(gx,"session");
var sessionType=gx.GetNestedType("Session",BindingFlags.NonPublic)!;
var clientSettings=Activator.CreateInstance(nativeSettings.GetType())!;
var oldBar=Field(clientSettings,"defaultBar");
var client=Activator.CreateInstance(sessionType,BindingFlags.NonPublic|BindingFlags.Instance,null,new object?[]{null,3,7,clientSettings},null)!;
sessionField.SetValue(null,client);
var accept=AccessTools.Method(sessionType,"Accept");
object PageOf(object obj,string id)=>AccessTools.Method(sessionType,"Get").Invoke(obj,new object[]{id})!;
void LoadBar(object obj,string id,string? record=null,string? sent=null)=>accept.Invoke(obj,new object?[]{PageOf(obj,id),record??Exchange(3,id),sent});
var mainPage=PageOf(client,"default");
LoadBar(client,"default");
LoadBar(client,"index");
var replica=Field(client,"Saved");
Check(ReferenceEquals(AccessTools.PropertyGetter(Native(ga,"Gizmos","GizmoBars"),"Saved").Invoke(null,null),replica),"LFS editor reads the colony pawn replica");
Check(((System.Collections.IDictionary)Field(replica,"bars")).Count==0 && ((HashSet<string>)Field(replica,"onSet")).Contains("Human123"),
    "lazy index keeps enabled status without loading pawn bars");
Check(((System.Collections.IList)Field(Field(clientSettings,"multiBar"),"folders")).Count==0,"multi bar remains unloaded");
LoadBar(client,"multi");LoadBar(client,"pawn.Human123");
var profilePath=Path.Combine(Path.GetTempPath(),"gizmo-profile-"+Guid.NewGuid().ToString("N")+".xml");
try
{
    var profile=(ModSettings)clientSettings;
    Scribe.saver.InitSaving(profilePath,"SettingsBlock");
    Scribe_Deep.Look(ref profile,"ModSettings");
    Scribe.saver.FinalizeSaving();
    Check(!File.ReadAllText(profilePath).Contains("Mana:Fire"),"colony folders never leak to local XML");
    Scribe.loader.InitLoading(profilePath);
    Scribe.EnterNode("ModSettings");
    try{profile.ExposeData();}finally{Scribe.ExitNode();}
    Scribe.loader.FinalizeLoading();
    Check((string)CallG("Encode",clientSettings,replica)! ==packed,"downloaded empty XML cannot replace the colony replica");
    Add(Field(clientSettings,"defaultBar"),"New",false);
    Check((bool)Field(mainPage,"Dirty") && !(bool)Field(PageOf(client,"multi"),"Dirty"),"only edited bar queued after settings reload");
    var edited=(string)AccessTools.Method(sessionType,"EncodePage").Invoke(client,new object[]{mainPage})!;
    var updated=Exchange(3,"default",1,edited);
    LoadBar(client,"default",updated,edited);
    Check((int)Field(mainPage,"Revision")==2 && (string)Field(mainPage,"Baseline")==edited,"controller acknowledges its own save");
    Check(Exchange(3,"default",1,answer.Split(':',2)[1])==updated,"second controller cannot replace a newer revision");
    Check(Stub.Messages.Select(x=>x.slot).SequenceEqual(new[]{8,12}),"host pushes only to other active controllers of this colony");
    var notice=Stub.Messages[0].text;
    var peerSettings=Activator.CreateInstance(nativeSettings.GetType())!;
    var peerSession=Activator.CreateInstance(sessionType,BindingFlags.NonPublic|BindingFlags.Instance,null,new object?[]{null,3,8,peerSettings},null)!;
    sessionField.SetValue(null,peerSession);
    LoadBar(peerSession,"default",answer);
    var peerPage=PageOf(peerSession,"default");
    var first=((System.Collections.IList)Field(Field(peerSettings,"defaultBar"),"folders"))[0];
    CallG("Receive",notice);
    CallG("ApplyPending",peerSession,peerPage);
    Check((int)Field(peerPage,"Revision")==2 && ReferenceEquals(first,((System.Collections.IList)Field(Field(peerSettings,"defaultBar"),"folders"))[1]),
        "second controller updates live and keeps open folder references");
    CallG("Receive","4:default:3:"+edited);
    CallG("Receive","3:default:1:"+edited);
    CallG("ApplyPending",peerSession,peerPage);
    Check((int)Field(peerPage,"Revision")==2,"foreign and stale notifications ignored");
    Stub.Messages.Clear();
    CallG("Publish",3,"default","3:"+new string('a',18000));
    Check(Stub.Messages.Count==2 && Stub.Messages[0].text=="3:default:3:","oversized live update requests immediate authenticated fetch");
    CallG("Leave");
    sessionField.SetValue(null,client);
    answer=updated;
}
finally
{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    CallG("Leave");
    if(File.Exists(profilePath))File.Delete(profilePath);
}
Check(ReferenceEquals(oldBar,Field(clientSettings,"defaultBar")),"leaving restores non-session layout");
LazyChecks.Run(gx,Check);
// Simulate joining, re-enabling a stored layout and opening multi selection.
var lazyStore=new PlayerPreferenceStore(null!);
((List<string>)Field(pawnBars,"customOn")).Clear();
lazyStore.Store("colony:3","gizmos.v1","7:"+CallG("Encode",nativeSettings,pawnBars));
var lazySettings=Activator.CreateInstance(nativeSettings.GetType())!;
var lazySession=Activator.CreateInstance(sessionType,BindingFlags.NonPublic|BindingFlags.Instance,null,new object?[]{null,3,7,lazySettings},null)!;
sessionField.SetValue(null,lazySession);
Stub.Connected=true;
var replicaBars=Field(lazySession,"Saved");
var requested=new List<string>();
Stub.Lookup=args=>{
    var id=(string)args[1];
    requested.Add(id);
    string payload=PreferenceCodec.Unpack((string[])args[3]);
    var data=(string)CallG("Exchange",lazyStore,(int)args[0],id,(int)args[2],payload)!;
    return data.StartsWith(args[2]+":") && payload.Length==0?Array.Empty<string>():PreferenceCodec.Pack(data);
};
void Pulse()=>CallG("Step",lazySession,Environment.TickCount64);
Pulse();
Check(requested.SequenceEqual(new[]{"default","index"}),"lazy join reads only the default bar and pawn index");
var testPawn=(Pawn)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
testPawn.def=new ThingDef{defName="Human"};testPawn.thingIDNumber=123;
var barsMap=(System.Collections.IDictionary)Field(replicaBars,"bars");
var defaultBar=Field(lazySettings,"defaultBar");
AccessTools.Method(replicaBars.GetType(),"SetCustom").Invoke(replicaBars,new[]{(object)testPawn,true,defaultBar});
Check(!barsMap.Contains("Human123"),"lazy activation waits for disabled custom bar before copying default");
Pulse();
Check(requested.Last()=="pawn.Human123" && barsMap.Contains("Human123") &&
    ((HashSet<string>)Field(replicaBars,"onSet")).Contains("Human123"),"lazy fetch restores dormant bar");
Pulse();
Check(lazyStore.Read("colony:3","gizmos.v2.pawn.Human123").StartsWith("8:") &&
    lazyStore.Read("colony:3","gizmos.v2.default").StartsWith("7:"),"lazy activation only writes the selected custom bar");
CallG("Showing",Field(lazySettings,"multiBar"));
Pulse();
Check(requested.Contains("multi") && ((System.Collections.IList)Field(Field(lazySettings,"multiBar"),"folders")).Count==1,
    "multi selection fetches the previously unloaded bar");
// A newer index may arrive before the previous pawn GET returns.
var dormant=PageOf(lazySession,"pawn.Human123");
var disableIndex=(string)CallG("EncodeIndex",new SortedDictionary<string,bool>{{"Human123",false}})!;
AccessTools.Field(dormant.GetType(),"Busy").SetValue(dormant,true);
LoadBar(lazySession,"index","9:"+disableIndex);
LoadBar(lazySession,"pawn.Human123","9:"+lazyStore.Read("colony:3","gizmos.v2.pawn.Human123").Split(':')[1]);
AccessTools.Field(dormant.GetType(),"Busy").SetValue(dormant,false);
Check(!((HashSet<string>)Field(replicaBars,"onSet")).Contains("Human123"),"delayed custom bar cannot re-enable a disabled pawn");
// The host accepted an edit, its acknowledgement was lost, and the same user edited again.
var lazyPage=PageOf(lazySession,"default");
Add(defaultBar,"Sent",false);
var queued=(string)AccessTools.Method(sessionType,"EncodePage").Invoke(lazySession,new object[]{lazyPage})!;
var lost=(string)CallG("Exchange",lazyStore,3,"default",7,queued)!;
AccessTools.Field(lazyPage.GetType(),"InFlight").SetValue(lazyPage,queued);
AccessTools.Field(lazyPage.GetType(),"Busy").SetValue(lazyPage,true);
AccessTools.Field(lazyPage.GetType(),"Deadline").SetValue(lazyPage,0L);
AccessTools.Field(lazyPage.GetType(),"NextPoll").SetValue(lazyPage,0L);
Add(defaultBar,"Later",false);
Pulse();
Check((bool)Field(lazyPage,"Dirty") && (int)Field(lazyPage,"Revision")==8,"late acknowledgement preserves newer local edit");
Pulse();
Check(lazyStore.Read("colony:3","gizmos.v2.default").StartsWith("9:") &&
    (string)Field(((System.Collections.IList)Field(defaultBar,"folders"))[0]!,"name")=="Later","retry commits latest edit at current revision");
// The roster can change before the throttled UI tick disposes its old replica.
Stub.DeferGizmos=true;
AccessTools.Field(lazyPage.GetType(),"NextPoll").SetValue(lazyPage,0L);
Stub.Lookup=_=>PreferenceCodec.Pack("10:"+answer.Split(':',2)[1]);
CallG("StepPage",lazySession,lazyPage,Environment.TickCount64);
var oldReply=Stub.Reply!;
Stub.Roster=new[]{Peer(7,4)};
oldReply();
Check((int)Field(lazyPage,"Revision")==9,"late layout reply is discarded after reassignment before the UI tick");
Stub.Roster=new[]{Controller(spectator:true)};
oldReply();
Check((int)Field(lazyPage,"Revision")==9,"late layout reply is discarded after becoming a spectator");
Stub.Connected=false;
Stub.Roster=new[]{Controller()};
oldReply();
Check((int)Field(lazyPage,"Revision")==9,"late layout reply is discarded after leaving the session");
Stub.DeferGizmos=false;
CallG("Leave");
Stub.Lookup=null;
var portraitDll=Assembly.LoadFrom(Path.Combine(repo,"MPCompat_LfsColonistPortrait/Assemblies/MPCompat_LfsColonistPortrait.dll"));
var portrait=portraitDll.GetType("MPCompat_LfsColonistPortrait.PawnOrderSync",true)!;
var ps=Activator.CreateInstance(portraitDll.GetType("MPCompat_LfsColonistPortrait.PortraitOrderStore",true)!,new object?[]{null})!;
var set=AccessTools.Method(ps.GetType(),"Save");var read=AccessTools.Method(ps.GetType(),"Read");
set.Invoke(ps,new object[]{"A","10:1,20:2"});set.Invoke(ps,new object[]{"B","10:2,20:1"});
Check((string)read.Invoke(ps,new object[]{"A"})! =="10:1,20:2"&&(string)read.Invoke(ps,new object[]{"B"})! =="10:2,20:1","same pawn IDs, different personal ordering");
var dec=AccessTools.Method(portrait,"Decode");var enc=AccessTools.Method(portrait,"Encode");
var order=(Dictionary<int,int>)dec.Invoke(null,new object[]{"12:5,3:1",256})!;
Check((string)enc.Invoke(null,new object[]{order})! =="3:1,12:5","portrait order stable codec");
var vanillaSort=AccessTools.Method(typeof(PlayerPawnsDisplayOrderUtility),"Sort",new[]{typeof(List<Pawn>)});
var sites=AccessTools.GetDeclaredMethods(typeof(ColonistBar)).Where(m=>m.GetMethodBody()!=null&&PatchProcessor.GetOriginalInstructions(m).Any(i=>i.Calls(vanillaSort))).ToList();
Check(sites.Count>0,"installed vanilla portrait sort sites");
foreach(var m in sites)h.Patch(m,transpiler:new HarmonyMethod(portrait,"SortTranspiler"));
h.Patch(AccessTools.Method(typeof(ColonistBar),"Reorder",new[]{typeof(int),typeof(int),typeof(int)}),prefix:new HarmonyMethod(portrait,"VanillaReorderPrefix"));
var dr=Native(po,"ColonistPortrait","BarDrawer");var cl=Native(po,"ColonistPortrait","Cluster");
h.Patch(AccessTools.Method(dr,"Reorder",new[]{cl,typeof(int),typeof(int)}),prefix:new HarmonyMethod(portrait,"BarDrawer_Reorder_Prefix"));
h.Patch(AccessTools.Method(dr,"Place",new[]{typeof(Pawn),typeof(int)}),prefix:new HarmonyMethod(portrait,"BarDrawer_Place_Prefix"));
h.Patch(AccessTools.Method(dr,"PlaceBefore",new[]{typeof(Pawn),typeof(Pawn)}),prefix:new HarmonyMethod(portrait,"PlaceBeforePrefix"));
h.Patch(AccessTools.Method(dr,"PlaceAfter",new[]{typeof(Pawn),typeof(Pawn)}),prefix:new HarmonyMethod(portrait,"PlaceAfterPrefix"));
Check(true,"private order hooks bind against installed 1.7 assemblies");
// Isolated Verse save, not a real user save. Both player-keyed stores survive reload.
var path=Path.Combine(Path.GetTempPath(),"player-preferences-probe-"+Guid.NewGuid().ToString("N")+".xml");
try{
    var saving=store;
    var ordersSaving=(PortraitOrderStore)ps;
    Scribe.saver.InitSaving(path,"probe");
    Scribe_Deep.Look(ref saving,"preferences",new object[]{null!});
    Scribe_Deep.Look(ref ordersSaving,"orders",new object[]{null!});
    Scribe.saver.FinalizeSaving();
    PlayerPreferenceStore restored=null!;PortraitOrderStore orderRestored=null!;
    Scribe.loader.InitLoading(path);
    Scribe_Deep.Look(ref restored,"preferences",new object[]{null!});
    Scribe_Deep.Look(ref orderRestored,"orders",new object[]{null!});
    Scribe.loader.FinalizeLoading();
    Check((string)CallG("Exchange",restored,3,"default",-1,"")! ==answer,"colony layout persists through Verse save/reload");
    Check(restored.Read("userA","favorites")==a&&restored.Read("userB","favorites")==b&&restored.Read("userB","roles")==roles,"Verse save restores preferences per owner");
    Check((string)read.Invoke(orderRestored,new object[]{"A"})! == "10:1,20:2"&&(string)read.Invoke(orderRestored,new object[]{"B"})! == "10:2,20:1","Verse save restores personal portrait sort");
}finally{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(path))File.Delete(path);
}

Console.WriteLine("ALL PERSONAL PREFERENCE PROBES PASSED");
public static class Stub
{
    public static bool Actor(ref int __result){__result=7;return false;}
    public static bool SkipWrite()=>false;
    public static bool Connected;
    public static string Key="";
    public static int Writes;
    public static Action? Reply;
    public static readonly PlayerPreferenceStore Host=new(null!);
    public static bool GetHost(ref PlayerPreferenceStore __result){__result=Host;return false;}
    public static bool GetKey(ref string __result){__result=Key;return false;}
    public static Func<object[],string[]>? Lookup;
    public static bool DeferGizmos;
    public static bool Request(object[] __2,Action<ActionStatus,object?,string> __3)
    {
        if(__2.Length==4 && Lookup!=null)
        {
            __3(ActionStatus.Pending,null,"");
            var response=Lookup(__2);
            if(DeferGizmos)Reply=()=>__3(ActionStatus.Completed,response,"");
            else __3(ActionStatus.Completed,response,"");
            return false;
        }
        if(__2.Length==1){
            var response=PreferenceCodec.Pack(Host.Read(Key,(string)__2[0]));
            __3(ActionStatus.Pending,null,"");
            Reply=()=>__3(ActionStatus.Completed,response,"");
        }else{
            Writes++;
            Host.Store(Key,(string)__2[0],PreferenceCodec.Unpack((string[])__2[1]));
            __3(ActionStatus.Completed,true,"");
        }
        return false;
    }
    public static bool Session(ref bool __result){__result=Connected;return false;}
    public static bool Offline(ref bool __result){__result=false;return false;}
    public static MpPlayer[] Roster=Array.Empty<MpPlayer>();
    public static readonly List<(int slot,string text)> Messages=new();
    public static bool Players(ref IReadOnlyList<MpPlayer> __result){__result=Roster;return false;}
    public static bool Player(int __0,ref MpPlayer __result){__result=Roster.FirstOrDefault(peer=>peer.Slot==__0)!;return false;}
    public static bool Send(int __0,string __1,string __2,ref bool __result)
    {
        if(__0<0||__2.Length>16384)throw new Exception("invalid CT notification");
        Messages.Add((__0,__2));__result=true;return false;
    }
}
