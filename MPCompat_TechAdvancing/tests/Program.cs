using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_TechAdvancing;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("RW_GAME missing");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("RW_WS missing");
AssemblyLoadContext.Default.Resolving += (ctx,name) => File.Exists(Path.Combine(game,name.Name+".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")) : null;
int checks = 0;
void Check(bool ok,string description)
{
    if(!ok) throw new Exception(description);
    Console.WriteLine("OK "+description); checks++;
}
var shim = new Harmony("isolated.tech.probe");
shim.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.Available)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
shim.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
Check(ScopedTech.AcceptedDeclaration("host|entries")&&!ScopedTech.AcceptedDeclaration("refused|test")&&!ScopedTech.AcceptedDeclaration(null),"CT host/local declaration refusals fail closed");
var ct=Assembly.LoadFrom(Path.Combine(ws,"3825809806","Assemblies","ColonyTogether.Prototype.dll"));
var ta=Assembly.LoadFrom(Path.Combine(game,"Mods","TechAdvancing_735268789","1.7","Assemblies","TechAdvancing.dll"));
var pg=Assembly.LoadFrom(Path.Combine(ws,"3522893553","1.6","Assemblies","ProgressionGravship.dll"));
Check((bool)AccessTools.Method(typeof(ScopedTech),"Bind").Invoke(null,null),"actual CT research bank and TA settings bindings");
Check(AccessTools.Method("TechAdvancing.TA_ResearchManager:Postfix",Type.EmptyTypes)!=null &&
    AccessTools.Method("TechAdvancing.TA_ResearchManager:RecalculateTechlevel",new[]{typeof(bool)})!=null &&
    AccessTools.PropertyGetter(typeof(StorytellerComp_ImportantQuest),"Props")?.ReturnType==typeof(StorytellerCompProperties_ImportantQuest),
    "real TA mutation and storyteller gate signatures");
var cost=AccessTools.PropertyGetter(typeof(ResearchProjectDef),nameof(ResearchProjectDef.CostApparent));
var progress=AccessTools.PropertyGetter(typeof(ResearchProjectDef),nameof(ResearchProjectDef.ProgressApparent));
var performed=AccessTools.Method(typeof(ResearchManager),nameof(ResearchManager.ResearchPerformed),new[]{typeof(float),typeof(Pawn)});

foreach(var targetName in new[]{
    "ProgressionGravship.StorytellerComp_ImportantQuest_BeenGivenQuest_Patch:Postfix",
    "ProgressionGravship.VanillaGravshipExpanded_StorytellerComp_ImportantQuestAfterResearch_BeenGivenQuest_Patch:Postfix"})
{
    var method=AccessTools.Method(targetName);
    var instructions=PatchProcessor.ReadMethodBody(method).ToList();
    var field=(FieldInfo)AccessTools.Field(typeof(FactionDef),nameof(FactionDef.techLevel));
    Check(instructions.Count(x=>x.Key==OpCodes.Ldfld && Equals(x.Value,field))==1,"actual "+method.DeclaringType.Name+" reads tech level once");
}
var total=new[]{0,0,10,10,10,10,0,0};
var tribal=new[]{0,0,5,0,0,0,0,0};
var advanced=new[]{0,0,10,10,6,0,0,0};
Check(TechCalculation.RuleA(total,tribal,1)==TechLevel.Neolithic,"first unfinished primitive tier");
Check(TechCalculation.RuleA(total,advanced,1)==TechLevel.Industrial,"first unfinished industrial tier");
Check(TechCalculation.RuleB(total,tribal,0,50)==TechLevel.Undefined,"strict threshold equality does not advance");
Check(TechCalculation.RuleB(total,advanced,0,50)==TechLevel.Industrial,"strict threshold passed");
Check(TechCalculation.RuleA(total,total,1)==TechLevel.Ultra,"all completed reaches next level");
Check(TechCalculation.Base(TechLevel.Industrial,1)==TechLevel.Industrial &&
      TechCalculation.Base(TechLevel.Industrial,0)==TechLevel.Neolithic &&
      TechCalculation.Base(TechLevel.Neolithic,2)==TechLevel.Industrial,"scenario baseline and native forced options");
Check(TechCalculation.Level(TechLevel.Industrial,TechLevel.Spacer,TechLevel.Neolithic,true,false)==TechLevel.Medieval,
    "optional qualified-colonist cap");
Check(TechCalculation.Level(TechLevel.Neolithic,TechLevel.Spacer,TechLevel.Industrial,true,true)==TechLevel.Spacer,
    "qualified colony retains computed level");
var pr=new ResearchProjectDef {techprintCount=1,defName="TechprintProbe"};
var route=new ResearchProjectDef {defName="RouteProbe",hiddenPrerequisites=new(){pr}};
pr.prerequisites=new(){route};
Check(TechCalculation.NeedsTechprints(route,new()),"recursive techprint exclusion and cycle-safe traversal");
var cyclic=new ResearchProjectDef{defName="Cycle"};
cyclic.hiddenPrerequisites=new(){cyclic};
Check(!TechCalculation.NeedsTechprints(cyclic,new()),"cycle without techprint terminates");
var state=new TechState(null);
var record=AccessTools.Method(typeof(TechState),"Record");
bool Set(int key,TechEntry value)=>(bool)record.Invoke(state,new object[]{key,value});
var a=new TechEntry{Original=TechLevel.Neolithic,Baseline=TechLevel.Neolithic,A=TechLevel.Neolithic,Level=TechLevel.Neolithic};
var b=new TechEntry{Original=TechLevel.Industrial,Baseline=TechLevel.Industrial,A=TechLevel.Spacer,Level=TechLevel.Spacer,B=TechLevel.Industrial};
Check(Set(10,a)&&Set(20,b),"two independent records created");
Check(!Set(20,b)&&!Set(-1,b)&&state.Read(21)==null,"no duplicate replication or invalid id");
Check(state.Read(10).Level==TechLevel.Neolithic&&state.Read(20).Level==TechLevel.Spacer,"different faction levels");
var def=new FactionDef{isPlayer=true,techLevel=TechLevel.Industrial,defName="Shared"};
var fA=(Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));fA.def=def;fA.loadID=10;
var fB=(Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));fB.def=def;fB.loadID=20;
Check(ScopedTech.EffectiveLevel(fA)==TechLevel.Industrial && ScopedTech.EffectiveLevel(null)==TechLevel.Undefined,
    "outside MP preserves native shared definition and null startup fallback");
shim.Patch(AccessTools.PropertyGetter(typeof(ScopedTech),"Separate"),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Separate)));
shim.Patch(AccessTools.PropertyGetter(typeof(TechState),nameof(TechState.Of)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Store)));
shim.Patch(AccessTools.PropertyGetter(typeof(Faction),nameof(Faction.OfPlayer)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Player)));
Stubs.State=state;Stubs.IsSeparate=true;
foreach(var target in new[]{cost,progress,performed})
{
    shim.Patch(target,transpiler:new HarmonyMethod(typeof(ScopedTech),nameof(ScopedTech.ReplaceFactionLevel)));
    Check(Harmony.GetPatchInfo(target).Transpilers.Any(x=>x.owner=="isolated.tech.probe"),"real "+target.Name+" cost transpiler applied");
}
Check(ScopedTech.EffectiveLevel(fA)==TechLevel.Neolithic&&ScopedTech.EffectiveLevel(fB)==TechLevel.Spacer&&
    def.techLevel==TechLevel.Industrial,"same FactionDef never overwritten by scoped query");
var project=new ResearchProjectDef {baseCost=100,techLevel=TechLevel.Industrial};
Stubs.Own=fA;var aCost=project.CostApparent;
Stubs.Own=fB;var bCost=project.CostApparent;
Check(aCost>bCost&&bCost==100f,"actual vanilla apparent cost uses each caller's colony tech");
Stubs.IsSeparate=false;Check(project.CostApparent==100f,"shared research mode preserves native cost");
// Exercise Refresh itself with the installed CT bank layout, real ResearchManager
// instances and actual TA settings. Only the live game/session lookups are stubbed.
var bankType=ct.GetType("ColonyTogether.ColonyResearchGame",true);
Stubs.Bank=Activator.CreateInstance(bankType,new object[]{null});
var primary=new ResearchManager();
var guest=new ResearchManager();
AccessTools.Field(bankType,"PrimaryFaction").SetValue(Stubs.Bank,10);
AccessTools.Field(bankType,"Primary").SetValue(Stubs.Bank,primary);
var others=(Dictionary<int,ResearchManager>)AccessTools.Field(bankType,"Colonies").GetValue(Stubs.Bank);
others.Add(20,guest);
Stubs.Factions=new FactionManager();
Stubs.Factions.AllFactionsListForReading.AddRange(new[]{fA,fB});
shim.Patch(AccessTools.PropertyGetter(typeof(Find),nameof(Find.FactionManager)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Manager)));
void StubLookup(string field,string method) =>
    AccessTools.Field(typeof(ScopedTech),field).SetValue(null,AccessTools.Method(typeof(Stubs),method));
StubLookup("bankGetter",nameof(Stubs.GetBank));
StubLookup("scenarioOf",nameof(Stubs.GetScenario));
StubLookup("isColony",nameof(Stubs.Colony));
Scenario Start(FactionDef startingDef)
{
    var part=new ScenPart_PlayerFaction();
    AccessTools.Field(typeof(ScenPart_PlayerFaction),"factionDef").SetValue(part,startingDef);
    var scenario=new Scenario();
    AccessTools.Field(typeof(Scenario),"playerFaction").SetValue(scenario,part);
    return scenario;
}
Stubs.Picks[10]=Start(new FactionDef{isPlayer=true,techLevel=TechLevel.Neolithic,defName="PlayerTribe"});
Stubs.Picks[20]=Start(def);
var stone=new ResearchProjectDef{baseCost=100,techLevel=TechLevel.Neolithic,defName="TribalProbe"};
project.defName="IndustrialProbe";
var defs=DefDatabase<ResearchProjectDef>.AllDefsListForReading;
defs.AddRange(new[]{stone,project});
Stubs.IsSeparate=true;
Stubs.State=new TechState(null);
void Refresh()=>AccessTools.Method(typeof(ScopedTech),"Refresh").Invoke(null,new object[]{Stubs.State});
Refresh();
Check(ScopedTech.EffectiveLevel(fA)==TechLevel.Neolithic&&ScopedTech.EffectiveLevel(fB)==TechLevel.Industrial,
    "actual CT bank with shared faction def derives tribal and industrial scenario levels");
shim.Patch(AccessTools.Method(typeof(ResearchProjectDef),"CostFactor",new[]{typeof(TechLevel)}),
    postfix:new HarmonyMethod(AccessTools.Method("TechAdvancing.TA_ReplaceResearchProjectDef:Postfix")));
Stubs.Own=fA;var tribalCost=project.CostApparent;
Stubs.Own=fB;var industrialCost=project.CostApparent;
Check(tribalCost==200f&&industrialCost==100f,"installed TA cost postfix: 200 tribal vs 100 industrial");
var completed=(Dictionary<ResearchProjectDef,float>)AccessTools.Field(typeof(ResearchManager),"progress").GetValue(guest);
completed[stone]=stone.Cost;
completed[project]=project.Cost;
Refresh();
Check(ScopedTech.EffectiveLevel(fA)==TechLevel.Neolithic&&ScopedTech.EffectiveLevel(fB)==TechLevel.Spacer&&
    def.techLevel==TechLevel.Industrial,"guest-only research threshold changes no shared def or tribal level");
shim.Patch(AccessTools.PropertyGetter(typeof(Faction),nameof(Faction.OfPlayerSilentFail)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Player)));
bool Blocked(Faction owner)
{
    Stubs.Own=owner;
    object[] args={false};
    AccessTools.Method(typeof(ScopedTech),"VgeGravshipGate").Invoke(null,args);
    return (bool)args[0];
}
Check(Blocked(fA)&&!Blocked(fB),"only the promoted guest passes the VGE Gravship tech gate");
Stubs.Picks.Remove(10);
Refresh();
Check(ScopedTech.EffectiveLevel(fA)==TechLevel.Neolithic,"temporarily missing scenario does not replace a known tribal origin with shared Industrial");
Stubs.Picks[10]=Start(def);
Refresh();
Check(Stubs.State.Read(10).Original==TechLevel.Industrial,"a real CT pick takes precedence over the stored fallback");
Stubs.Picks[10]=Start(new FactionDef{isPlayer=true,techLevel=TechLevel.Neolithic});
Refresh();
defs.Remove(stone);
defs.Remove(project);
Stubs.IsSeparate=false;
string fixture=Path.Combine(Path.GetTempPath(),"scoped-tech-probe-"+Guid.NewGuid().ToString("N")+".xml");
try
{
    var saving=Stubs.State;
    Scribe.saver.InitSaving(fixture,"probe");
    Scribe_Deep.Look(ref saving,"techStore",new object[]{null});
    Scribe.saver.FinalizeSaving();
    TechState restored=null;
    Scribe.loader.InitLoading(fixture);
    Scribe_Deep.Look(ref restored,"techStore",new object[]{null});
    Scribe.loader.FinalizeLoading();
    Check(restored.Read(10).Level==TechLevel.Neolithic&&restored.Read(20).Level==TechLevel.Spacer&&
        restored.Read(10).Original==TechLevel.Neolithic&&restored.Read(20).Original==TechLevel.Industrial,"actual Verse Scribe round-trip retains both levels and original scenario");
}
finally
{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(fixture))File.Delete(fixture);
}
// Exercise TA's real logging entry point. The last prefix captures calls that
// made it through the filter without sending anything to the game console.
var writer=ta.GetType("TechAdvancing.LogOutput",true).GetMethod("WriteLogMessage");
var levelType=ta.GetType("TechAdvancing.Errorlevel",true);
var filter=typeof(ScopedTech).Assembly.GetType("MPCompat_TechAdvancing.SerializationLog",true);
shim.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.InSession)),
    prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Session)));
shim.Patch(AccessTools.PropertyGetter(typeof(Current),nameof(Current.Game)),
    prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.GameForLog)));
AccessTools.Method(filter,"Install").Invoke(null,new object[]{shim,ta});
Check(Harmony.GetPatchInfo(writer)?.Prefixes.Count(p=>p.PatchMethod.DeclaringType==filter)==1,"TA logger filter installed once");
shim.Patch(writer,prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Capture)){priority=Priority.Last});
const string finished="Loading finished.", flushing="Flushing old Research Manager values.";
void Emit(string message,string level="Information")=>writer.Invoke(null,new[]{Enum.Parse(levelType,level), message});
void Pair(){Emit(finished);Emit(flushing);}
Stubs.Online=true;
Pair();Pair();
Check(Stubs.Messages.Count==4,"no current game keeps all startup messages");
Stubs.World=(Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
Stubs.Messages.Clear();
for(int i=0;i<1046;i++)Pair();
Check(Stubs.Messages.SequenceEqual(new[]{finished,flushing}),"1046 server pairs keep the first of each information message");
Stubs.Messages.Clear();
foreach(var level in Enum.GetNames(levelType).Where(x=>x!="Information"))
{
    Emit(finished,level);Emit(finished,level);
    Check(Stubs.Messages.Count==2,"retain identical messages at "+level+" severity");
    Stubs.Messages.Clear();
}
Emit("Loading finished. More details.");Emit("Loading finished. More details.");
Check(Stubs.Messages.Count==2,"other information is never filtered");
Stubs.Online=false;
Stubs.Messages.Clear();
Pair();Pair();
Check(Stubs.Messages.Count==4,"single player preserves both repeated messages");
Stubs.Online=true;
Stubs.World=(Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
Stubs.Messages.Clear();
Pair();Pair();
Check(Stubs.Messages.SequenceEqual(new[]{finished,flushing}),"a different game gets its own pair");
var managerType=ta.GetType("TechAdvancing.TA_ResearchManager",true);
var firstPass=AccessTools.Field(managerType,"firstpass");
firstPass.SetValue(null,false);
AccessTools.Method(managerType,"FlushCfg").Invoke(null,null);
Check((bool)firstPass.GetValue(null)&&Stubs.Messages.Count==2,"real TA FlushCfg still resets state with duplicate log suppressed");
Console.WriteLine("PASS "+checks+" isolated technology checks; no game or network session launched");
public static class Stubs
{
    public static object Bank;
    public static bool Online;
    public static Game World;
    public static readonly List<string> Messages=new();
    public static bool Session(ref bool __result){__result=Online;return false;}
    public static bool GameForLog(ref Game __result){__result=World;return false;}
    public static bool Capture(string __1){Messages.Add(__1);return false;}
    public static FactionManager Factions;
    public static Dictionary<int,Scenario> Picks=new();
    public static object GetBank()=>Bank;
    public static bool Colony(Faction f)=>f.def.isPlayer;
    public static Scenario GetScenario(Faction f)=>Picks.GetValueOrDefault(f.loadID);
    public static bool Manager(ref FactionManager __result){__result=Factions;return false;}
    public static TechState State;
    public static Faction Own;
    public static bool IsSeparate;
    public static bool Offline(ref bool __result){__result=false;return false;}
    public static bool Separate(ref bool __result){__result=IsSeparate;return false;}
    public static bool Store(ref TechState __result){__result=State;return false;}
    public static bool Player(ref Faction __result){__result=Own;return false;}
}
