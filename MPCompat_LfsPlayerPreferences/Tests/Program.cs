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
foreach(var prop in new[]{"Available","InSession","IsHost"})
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
    Check(restored.Read("userA","favorites")==a&&restored.Read("userB","favorites")==b&&restored.Read("userB","roles")==roles,"Verse save restores preferences per owner");
    Check((string)read.Invoke(orderRestored,new object[]{"A"})! == "10:1,20:2"&&(string)read.Invoke(orderRestored,new object[]{"B"})! == "10:2,20:1","Verse save restores personal portrait sort");
}finally{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(path))File.Delete(path);
}

Console.WriteLine("ALL PERSONAL PREFERENCE PROBES PASSED");
public static class Stub{public static bool Offline(ref bool __result){__result=false;return false;}}
