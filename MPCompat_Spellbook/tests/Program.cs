using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_Spellbook;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;
using MRK.Spellbook;

var game=Environment.GetEnvironmentVariable("RW_GAME")??throw new Exception("RW_GAME missing");
var ws=Environment.GetEnvironmentVariable("RW_WS")??throw new Exception("RW_WS missing");
AssemblyLoadContext.Default.Resolving+=(ctx,name)=>File.Exists(Path.Combine(game,name.Name+".dll"))?ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")):null;
void Check(bool ok,string description){if(!ok)throw new Exception(description);Console.WriteLine("OK "+description);}
var shim=new Harmony("isolated.spellbook.probe");
shim.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.Available)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
shim.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
var assembly=Assembly.LoadFrom(Path.Combine(ws,"3727983758","1.7","Assemblies","MRK.Spellbook.dll"));
var entry=assembly.GetType("MRK.Spellbook.MagicBookEntry",true);
var window=assembly.GetType("MRK.Spellbook.MagicBookWindow",true);
var ownerField=AccessTools.Field(entry,"Owner");
Check(ownerField.FieldType==typeof(object),"installed Spellbook Owner field");
Check(AccessTools.DeclaredMethod(window,"DrawGizmoTile",new[]{typeof(Rect),entry,typeof(float)})!=null
    &&AccessTools.DeclaredMethod(window,"HandleGizmoResult",new[]{entry,typeof(GizmoResult)})!=null
    &&AccessTools.DeclaredMethod(window,"ProcessEntryInput",new[]{entry,typeof(Event)})!=null,
    "three exact installed 1.7 child-gizmo hooks");
Check(AccessTools.Method(typeof(Multiplayer),nameof(Multiplayer.RegisterGizmoSubject),new[]{typeof(Func<object>)})!=null,"native API subject registration");
var type=typeof(Startup);
AccessTools.Field(type,"owner").SetValue(null,ownerField);
var active=AccessTools.Field(type,"current");
var first=(Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
var second=(Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
object node=RuntimeHelpers.GetUninitializedObject(entry);
ownerField.SetValue(node,second);
active.SetValue(null,first);
var parameters=new object[]{node,null};
AccessTools.Method(type,"Begin").Invoke(null,parameters);
Check(ReferenceEquals(active.GetValue(null),second)&&ReferenceEquals(parameters[1],first),"child owner overrides prior scope");
var nested=new object[]{null,null};
AccessTools.Method(type,"Begin").Invoke(null,nested);
Check(active.GetValue(null)==null,"unknown owner does not inherit stale subject");
AccessTools.Method(type,"End").Invoke(null,new[]{nested[1]});
Check(ReferenceEquals(active.GetValue(null),second),"nested restore");
AccessTools.Method(type,"End").Invoke(null,new[]{parameters[1]});
Check(ReferenceEquals(active.GetValue(null),first),"outer restore");
ownerField.SetValue(node,"non-Thing");
AccessTools.Method(type,"Begin").Invoke(null,new object[]{node,null});
Check(active.GetValue(null)==null,"non-Thing owner retains native selection");
var bookA=new BookLayout{Groups=new(){"Offense","Support"},GroupOrder=new(){"Support","Offense"},Collapsed=new(){"Offense"},Rules=new(){new(){Signature="fire",Group="Offense"},new(){Signature="heal",Group="Support"}},EntryOrder=new(){new(){Signature="fire2",Group="Offense"},new(){Signature="fire",Group="Offense"}},Sort=new(){new(){Group="Support",Mode=1}},Included=new(){"rare"},Excluded=new(){"ban"}};
var bookB=new BookLayout{Groups=new(){"Other"},GroupOrder=new(){"Other"},Rules=new(){new(){Signature="fire",Group="Other"}},Included=new(){"ban"}};
var settings=new MagicBookSettings();settings.AddGroup("LocalOnly");settings.Include("global-local");settings.windowWidth=800;
BookCodec.Apply(settings,10,bookA);BookCodec.Apply(settings,20,bookB);
Check(BookCodec.Encode(BookCodec.Capture(settings,10))==BookCodec.Encode(bookA)&&BookCodec.Encode(BookCodec.Capture(settings,20))==BookCodec.Encode(bookB),"native settings roundtrip preserves group/entry order and pawn isolation");
Check(settings.GroupNameFor(BookCodec.Sign(10,"fire"),BookCodec.Scope(10))=="Offense"&&settings.GroupNameFor(BookCodec.Sign(20,"fire"),BookCodec.Scope(20))=="Other","same spell signature distinct groups per pawn");
Check(settings.KnownGroups(BookCodec.Scope(10)).Where(x=>x!="").Order().SequenceEqual(new[]{"Offense","Support"}),"native group discovery");
Check(settings.GroupOrderFor("Support",BookCodec.Scope(10))<settings.GroupOrderFor("Offense",BookCodec.Scope(10))&&settings.EntryOrderFor(BookCodec.Sign(10,"fire2"),"Offense",BookCodec.Scope(10))<settings.EntryOrderFor(BookCodec.Sign(10,"fire"),"Offense",BookCodec.Scope(10)),"native display ordering uses shared layout");
Check(settings.IsIncluded(BookCodec.Sign(20,"ban"))&&settings.IsExcluded(BookCodec.Sign(10,"ban"))&&!settings.IsIncluded(BookCodec.Sign(10,"ban")),"membership stored independently per character");
settings.RenameGroup("Offense","Combat",BookCodec.Scope(10));settings.ApplyEntryOrder("Combat",BookCodec.Scope(10),new(){BookCodec.Sign(10,"fire"),BookCodec.Sign(10,"fire2")});var edited=BookCodec.Capture(settings,10);
Check(edited.GroupOrder.Contains("Combat")&&edited.EntryOrder[0].Signature=="fire"&&!BookCodec.Capture(settings,20).Groups.Contains("Combat"),"native rename + reorder persists isolated pawn");
Check(settings.KnownGroups().Contains("LocalOnly")&&settings.IsIncluded("global-local")&&settings.windowWidth==800,"global local preferences untouched");
var store=new PawnBookStore(null);var rec=BookCodec.DecodeRecord(store.Write(10,0,edited));var other=BookCodec.DecodeRecord(store.Write(20,0,bookB));
Check(rec.Revision==1&&other.Revision==1&&BookCodec.Encode(rec.Layout)==BookCodec.Encode(edited),"host creates per-pawn versioned record");
var conflict=BookCodec.DecodeRecord(store.Write(10,0,bookA));Check(conflict.Revision==1&&BookCodec.Encode(conflict.Layout)==BookCodec.Encode(edited),"stale concurrent write cannot overwrite another controller");
var secondController=BookCodec.DecodeRecord(store.Write(10,1,bookA));Check(secondController.Revision==2&&BookCodec.Encode(secondController.Layout)==BookCodec.Encode(bookA),"second controller updates same pawn record");
Check(BookCodec.DecodeRecord(store.Read(20)).Revision==1&&BookCodec.Encode(BookCodec.DecodeRecord(store.Read(20)).Layout)==BookCodec.Encode(bookB),"other pawn isolated from concurrent changes");
var wire=BookCodec.Pack(BookCodec.EncodeRecord(secondController));Check(BookCodec.Unpack(wire)==BookCodec.EncodeRecord(secondController),"bounded wire chunks");
var ct=Assembly.LoadFrom(Path.Combine(ws,"3825809806","Assemblies","ColonyTogether.Prototype.dll")).GetType("ColonyTogether.ModActionValues",true);var enc=AccessTools.Method(ct,"Encode");var dec=AccessTools.Method(ct,"Decode");var wireResult=(string[])dec.Invoke(null,new object[]{enc.Invoke(null,new object[]{wire,typeof(string[]),0}),typeof(string[]),0});Check(wireResult.SequenceEqual(wire),"actual CT wire codec roundtrip");
var native=assembly.GetType("MRK.Spellbook.GizmoGridDrawer_DrawGizmoGrid_Patch",true);var patch=typeof(BookCodec).Assembly.GetType("MPCompat_Spellbook.SharedBooks",true);
var build=AccessTools.Method(native,"BuildEntries",new[]{typeof(List<Gizmo>),typeof(IReadOnlyList<object>),typeof(object)});Check(build.ReturnType==typeof(List<MagicBookEntry>),"real native BuildEntries contract");
shim.Patch(build,postfix:new HarmonyMethod(patch,"BuildPost"));shim.Patch(AccessTools.Method(typeof(MagicBookSettings),"GroupScopeFor"),postfix:new HarmonyMethod(patch,"ScopePost"));
foreach(var n in new[]{"SetGroup","SetGroupCollapsed","ApplyGroupOrder","ApplyEntryOrder","AddGroup","RenameGroup","DeleteGroup","CycleSortMode","Include","Exclude","ResetRule"})shim.Patch(AccessTools.Method(typeof(MagicBookSettings),n),prefix:new HarmonyMethod(patch,"MutationBegin"),postfix:new HarmonyMethod(patch,"MutationEnd"),finalizer:new HarmonyMethod(patch,"MutationFinally"));
shim.Patch(AccessTools.Method(typeof(MagicBookSettings),"Commit"),prefix:new HarmonyMethod(patch,"CommitPrefix"));shim.Patch(AccessTools.Method(typeof(MagicBookSettings),"ExposeData"),prefix:new HarmonyMethod(patch,"BeforeExpose"),finalizer:new HarmonyMethod(patch,"AfterExpose"));Check(true,"native layout Harmony hooks successfully installed against actual target");
var path=Path.Combine(Path.GetTempPath(),"spellbook-layout-probe-"+Guid.NewGuid().ToString("N")+".xml");
try{var saving=store;Scribe.saver.InitSaving(path,"probe");Scribe_Deep.Look(ref saving,"books",new object[]{null!});Scribe.saver.FinalizeSaving();PawnBookStore restored=null!;Scribe.loader.InitLoading(path);Scribe_Deep.Look(ref restored,"books",new object[]{null!});Scribe.loader.FinalizeLoading();Check(BookCodec.DecodeRecord(restored.Read(10)).Revision==2&&BookCodec.Encode(BookCodec.DecodeRecord(restored.Read(10)).Layout)==BookCodec.Encode(bookA)&&BookCodec.Encode(BookCodec.DecodeRecord(restored.Read(20)).Layout)==BookCodec.Encode(bookB),"actual Verse Scribe restores both pawn layouts after reconnect/server reload");}
finally{if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();if(File.Exists(path))File.Delete(path);}
void Reject(Action action,string desc){try{action();}catch(InvalidOperationException){Console.WriteLine("OK rejects "+desc);return;}throw new Exception("Allowed "+desc);}
Reject(()=>BookCodec.Validate(new BookLayout{Included=new(){"same"},Excluded=new(){"same"}}),"conflicting membership");Reject(()=>BookCodec.Decode(new string('x',22001)),"oversized layout");Reject(()=>BookCodec.Validate(new BookLayout{Rules=new(){new(){Signature="x",Group="g"},new(){Signature="x",Group="z"}}}),"duplicate rule");
var localPath=Path.Combine(Path.GetTempPath(),"spellbook-local-probe-"+Guid.NewGuid().ToString("N")+".xml");
try{var localSave=settings;Scribe.saver.InitSaving(localPath,"probe");Scribe_Deep.Look(ref localSave,"settings");Scribe.saver.FinalizeSaving();string raw=File.ReadAllText(localPath);Check(!raw.Contains(BookCodec.Sign(20,"ban"))&&raw.Contains("global-local")&&BookCodec.Capture(settings,20).Included.Contains("ban"),"local settings save strips shared cached rows and restores live book");}
finally{if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();if(File.Exists(localPath))File.Delete(localPath);}
Console.WriteLine("PASS isolated Spellbook layout and subject probes; no live MP claim");
public static class Stubs{public static bool Offline(ref bool __result){__result=false;return false;}}
