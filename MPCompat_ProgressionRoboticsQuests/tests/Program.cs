using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_ProgressionRoboticsQuests;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var game=Environment.GetEnvironmentVariable("RW_GAME")??throw new Exception("RW_GAME missing");
var ws=Environment.GetEnvironmentVariable("RW_WS")??throw new Exception("RW_WS missing");
AssemblyLoadContext.Default.Resolving+=(ctx,name)=>File.Exists(Path.Combine(game,name.Name+".dll"))
    ?ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")):null;
int checks=0;
void Check(bool ok,string s){if(!ok)throw new Exception(s);Console.WriteLine("OK "+s);checks++;}
var shim=new Harmony("isolated.robotics.quest.probe");
shim.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.Available)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
shim.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
Check(RoboticsQuestRouting.AcceptedDeclaration("host|records")&&!RoboticsQuestRouting.AcceptedDeclaration("refused|test")&&!RoboticsQuestRouting.AcceptedDeclaration(null),"CT host/local declaration refusals fail closed");
var ct=Assembly.LoadFrom(Path.Combine(ws,"3825809806","Assemblies","ColonyTogether.Prototype.dll"));
var robotics=Assembly.LoadFrom(Path.Combine(ws,"3736402055","1.6","Assemblies","ProgressionRobotics2.dll"));
Check((bool)AccessTools.Method(typeof(RoboticsQuestRouting),"Bind").Invoke(null,null),"real CT owner scope/clock/tag/Robotics definition bindings");
var native=AccessTools.Method("ProgressionRobotics2.ResearchManager_FinishProject_Patch:Postfix",new[]{typeof(ResearchProjectDef),typeof(Pawn)});
var finish=AccessTools.Method(typeof(ResearchManager),nameof(ResearchManager.FinishProject),new[]{typeof(ResearchProjectDef),typeof(bool),typeof(Pawn),typeof(bool)});
Check(native!=null&&finish!=null,"real 1.7 research completion and Robotics postfix");
shim.Patch(finish,postfix:new HarmonyMethod(typeof(RoboticsQuestRouting),"Finished"));
Check(Harmony.GetPatchInfo(finish).Postfixes.Any(x=>x.owner=="isolated.robotics.quest.probe"),"replacement Harmony postfix signature accepted");
AccessTools.Field(typeof(RoboticsQuestRouting),"nativePostfix").SetValue(null,native);
var managerA=(ResearchManager)RuntimeHelpers.GetUninitializedObject(typeof(ResearchManager));
var managerB=(ResearchManager)RuntimeHelpers.GetUninitializedObject(typeof(ResearchManager));
var managerC=(ResearchManager)RuntimeHelpers.GetUninitializedObject(typeof(ResearchManager));
var bank=new Dictionary<int,ResearchManager>{{101,managerA},{202,managerB}};
Check(RoboticsQuestRouting.ManagerOwner(bank,managerB)==202&&RoboticsQuestRouting.ManagerOwner(bank,managerC)==-1,
    "exact manager identifies guest, absent manager never uses host fallback");
bank[303]=managerB;
Check(RoboticsQuestRouting.ManagerOwner(bank,managerB)==-1&&RoboticsQuestRouting.ManagerOwner(bank,null)==-1,
    "ambiguous or missing manager rejected");
Check(RoboticsQuestRouting.SelectMap(22,new[]{10,22,10})==22,"prefer researcher's own loaded settlement");
Check(RoboticsQuestRouting.SelectMap(33,new[]{20,10})==10,"foreign/unloaded map replaced by stable own fallback");
Check(RoboticsQuestRouting.SelectMap(10,Array.Empty<int>())==-1,"no owned settlement means defer, never random player map");
var project=new ResearchProjectDef{defName="ProbeResearch"};
var quest=new QuestScriptDef{defName="ProbeQuest"};
DefDatabase<ResearchProjectDef>.Add(project);DefDatabase<QuestScriptDef>.Add(quest);
var state=new ResearchQuestStore(null);
Check(state.Add(101,10,project,quest,2500)&&state.Add(202,22,project,quest,5000),
    "same project schedules independently in two colonies");
Check(!state.Add(101,20,project,quest,2500)&&!state.Add(0,20,project,quest,2500)&&!state.Add(101,10,null,quest,1)&&
    !state.Add(101,10,project,quest,-1),"reject duplicate, invalid owner, absent project, invalid delay");
var first=state.Pending().Single(r=>r.FactionId==101);
AccessTools.Method(typeof(ResearchQuestStore),"MarkScheduled").Invoke(state,new object[]{first});
Check(state.Pending().Single().FactionId==202&&!state.Add(101,10,project,quest,1),
    "successful enqueue is deduplicated across later callbacks");
var owner=(Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
owner.def=new FactionDef{isPlayer=true};owner.loadID=202;
var parms=new IncidentParms{forced=true,questScriptDef=quest};
var tag=AccessTools.Method("ColonyTogether.ColonyIncidents:TagFor",new[]{typeof(IncidentParms),typeof(Faction)});
var read=AccessTools.Method("ColonyTogether.ColonyIncidents:Owner",new[]{typeof(IncidentParms)});
tag.Invoke(null,new object[]{parms,owner});
Check((int)read.Invoke(null,new object[]{parms})==202,"actual native CT incident owner tag");
var saveHook=AccessTools.Method("ColonyTogether.ColonyIncidentSave:Postfix");
shim.Patch(AccessTools.Method(typeof(IncidentParms),"ExposeData"),postfix:new HarmonyMethod(saveHook));
string path=Path.Combine(Path.GetTempPath(),"robotics-quests-probe-"+Guid.NewGuid().ToString("N")+".xml");
try
{
    var saving=state;var savingParms=parms;
    Scribe.saver.InitSaving(path,"probe");
    Scribe_Deep.Look(ref saving,"pendingQuests",new object[]{null});
    Scribe_Deep.Look(ref savingParms,"incident");
    Scribe.saver.FinalizeSaving();
    ResearchQuestStore restored=null;IncidentParms restoredParms=null;
    Scribe.loader.InitLoading(path);
    Scribe_Deep.Look(ref restored,"pendingQuests",new object[]{null});
    Scribe_Deep.Look(ref restoredParms,"incident");
    Scribe.loader.FinalizeLoading();
    Check(restored.Pending().Single().FactionId==202&&restored.Pending().Single().PreferredMapId==22&&
        restored.Pending().Single().DelayTicks==5000&&!restored.Add(101,10,project,quest,5),
        "actual Verse Scribe restores pending and scheduled dedup records");
    Check((int)read.Invoke(null,new object[]{restoredParms})==202,"actual CT incident owner survives native IncidentParms Scribe");
}
finally
{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(path))File.Delete(path);
}
Console.WriteLine("PASS "+checks+" isolated Robotics routing checks; no game or network session launched");
public static class Stubs{public static bool Offline(ref bool __result){__result=false;return false;}}