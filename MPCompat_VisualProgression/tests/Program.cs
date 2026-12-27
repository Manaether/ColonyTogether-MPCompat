using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_VisualProgression;
using RimWorld;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("RW_GAME missing");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("RW_WS missing");
AssemblyLoadContext.Default.Resolving += (ctx, name) =>
    File.Exists(Path.Combine(game,name.Name+".dll")) ? ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")) : null;
void Check(bool ok, string description){ if(!ok) throw new Exception(description); Console.WriteLine("OK "+description); }
var vp = Assembly.LoadFrom(Path.Combine(ws,"3834891951","1.7","Assemblies","VisualProgression.dll"));
var ct = Assembly.LoadFrom(Path.Combine(ws,"3825809806","Assemblies","ColonyTogether.Prototype.dll"));
var made = vp.GetType("VisualProgression.MadeItemLookHook",true);
var job = vp.GetType("VisualProgression.JobProductLookHook",true);
var gathering = made.GetNestedType("DuringGathering", BindingFlags.Public | BindingFlags.NonPublic);
var originalPrefix = AccessTools.Method(gathering,"Prefix");
var originalFinalizer = AccessTools.Method(gathering,"Finalizer");
bool Enter()
{
    object[] args = {false};
    originalPrefix.Invoke(null,args);
    return (bool)args[0];
}
void Exit(bool prior) => originalFinalizer.Invoke(null,new object[]{prior});
bool ThreadPrior()
{
    bool found=false; Exception error=null;
    var thread = new Thread(() =>
    {
        try { found=Enter(); Exit(found); }
        catch(Exception ex){ error=ex; }
    });
    thread.Start(); thread.Join();
    if(error!=null) throw error;
    return found;
}
// Simulate the native Harmony invocation surface before installing MPCompat.
var originalGameWrapper = new Harmony("isolated.vp.native-wrapper");
var boundary = AccessTools.Method(typeof(ExistingNativeWrapper), nameof(ExistingNativeWrapper.Run));
originalGameWrapper.Patch(boundary, prefix:new HarmonyMethod(originalPrefix), finalizer:new HarmonyMethod(originalFinalizer));
var baselineSeen = false;
ExistingNativeWrapper.Run(()=>baselineSeen=ThreadPrior());
Check(baselineSeen,"reproduced leak from already invoked Harmony wrapper");
var originalPrior=Enter();
Check(!originalPrior,"original production marker begins false");
Check(ThreadPrior(),"reproduced installed VP cross-thread marker leak");
Exit(originalPrior);
var targets=ProductionIsolation.Bind(vp);
Check(targets.Length==17,"all 17 actual VP marker consumers bound");
Check(ProductionIsolation.Install(vp)==17,"all 17 actual VP transpilers installed");

// The actual patched Harmony wrapper was JIT'd before we installed MPCompat.
bool fromWrapper=false;
ExistingNativeWrapper.Run(()=>fromWrapper=ProductionIsolation.MakingProducts&&!ThreadPrior());
Check(fromWrapper,"previously invoked Harmony wrapper now uses isolated marker");
Check(!ProductionIsolation.MakingProducts,"wrapper finalizer restores thread state");
var lateBoundary=AccessTools.Method(typeof(ExistingNativeWrapper),nameof(ExistingNativeWrapper.LateRun));
originalGameWrapper.Patch(lateBoundary,prefix:new HarmonyMethod(originalPrefix),finalizer:new HarmonyMethod(originalFinalizer));
bool lateSeen=false; ExistingNativeWrapper.LateRun(()=>lateSeen=ProductionIsolation.MakingProducts&&!ThreadPrior());
Check(lateSeen&&!ProductionIsolation.MakingProducts,"wrapper added later by VP job scan uses thread-local state");
bool threw=false;
try { ExistingNativeWrapper.Run(()=>throw new InvalidOperationException("fixture")); }
catch(InvalidOperationException) { threw=true; }
Check(threw&&!ProductionIsolation.MakingProducts,"Harmony finalizer runs on exception");

// Reinvoke real original prefix/finalizer after Harmony patch, not a fake copy.
var prior=Enter();
Check(!prior&&ProductionIsolation.MakingProducts,"real prefix writes worker-local marker");
var nested=Enter();
Check(nested,"nested prefix retains prior state");
Exit(nested);
Check(ProductionIsolation.MakingProducts,"nested finalizer retains outer state");
Check(!ThreadPrior(),"other thread no longer inherits outer production flag");
Check(ProductionIsolation.MakingProducts,"other thread cannot clear current worker flag");
Exit(prior);
Check(!ProductionIsolation.MakingProducts,"outer finalizer restores original state");

// Test the dynamic JobProduct marker on an actual reviewed method key.
var field=AccessTools.Field(job,"itemsByMethod");
var table=(Dictionary<(Module,int),HashSet<ThingDef>>)field.GetValue(null);
var focus=new ThingDef {defName="ProbeProduct"};
var unrelated=new ThingDef {defName="ProbeUnrelated"};
table[(originalPrefix.Module,originalPrefix.MetadataToken)]=new HashSet<ThingDef>{focus};
var mark=AccessTools.Method(job,"MarkPrefix");
var clear=AccessTools.Method(job,"MarkFinalizer");
var isMaking=AccessTools.Method(job,"IsMaking");
object[] markerArgs={originalPrefix,null};
mark.Invoke(null,markerArgs);
Check((bool)isMaking.Invoke(null,new object[]{focus}),"real dynamic job prefix marks product");
Check(!(bool)isMaking.Invoke(null,new object[]{unrelated}),"unrelated item never marked");
bool cross=false; var otherWorker=new Thread(()=>cross=(bool)isMaking.Invoke(null,new object[]{focus}));
otherWorker.Start(); otherWorker.Join(); Check(!cross,"job marker is not visible on other worker");
clear.Invoke(null,new[]{markerArgs[1]});
Check(!(bool)isMaking.Invoke(null,new object[]{focus}),"real job finalizer clears marker");
Check(CatalogLook.Bind(vp),"screen faction and worker binding on real installed CT");
var offlineApi=new Harmony("isolated.vp.catalog.offline-api");
offlineApi.Patch(AccessTools.Method(typeof(RimworldMultiplayer.Api.Multiplayer),"Supports"),prefix:new HarmonyMethod(typeof(ExistingNativeWrapper),nameof(ExistingNativeWrapper.OfflinePref)));
Check(CatalogLook.Install(vp),"actual catalog and Game.UpdatePlay hooks install offline");
Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(Game),"UpdatePlay")).Owners.Contains(CatalogLook.HarmonyId),"real Game.UpdatePlay receives refreshing postfix");
new Harmony(CatalogLook.HarmonyId).UnpatchAll(CatalogLook.HarmonyId); offlineApi.UnpatchAll("isolated.vp.catalog.offline-api");
var tribe = new Faction {def=new FactionDef {techLevel=TechLevel.Neolithic}};
var industry = new Faction {def=new FactionDef {techLevel=TechLevel.Industrial}};
var age=TechLevel.Industrial;
Check(CatalogLook.ResolveAge(false,false,tribe,ref age)&&age==TechLevel.Industrial,"singleplayer original catalog age untouched");
Check(CatalogLook.ResolveAge(true,false,tribe,ref age)&&age==TechLevel.Neolithic,"host screen age replaces guest industrial callback age");
Check(CatalogLook.ResolveAge(true,false,industry,ref age)&&age==TechLevel.Industrial,"guest screen catalog can remain industrial");
Check(!CatalogLook.ResolveAge(true,true,industry,ref age),"worker catalog mutation skipped");
Check(!CatalogLook.ResolveAge(true,false,null,ref age),"unbound own colony leaves catalog untouched");
Check(!CatalogLook.ResolveAge(true,false,new Faction{def=new FactionDef{techLevel=TechLevel.Undefined}},ref age),"undefined colony age leaves catalog untouched");
// Optional scoped tech bridge: use the same shared FactionDef for distinct factions.
var scopedFaction = new Faction {def=industry.def};
Check(ReferenceEquals(scopedFaction.def,industry.def),"shared faction def reproduces CT clone shape");
Check(TechLook.EffectiveLevel(scopedFaction)==TechLevel.Industrial,"missing optional bridge uses native fallback");
// Fixture for the exact public scoped-tech contract; no real CT session in this process.
var api = new Harmony("isolated.vp.session");
api.Patch(AccessTools.PropertyGetter(typeof(RimworldMultiplayer.Api.Multiplayer),"InSession"),prefix:new HarmonyMethod(typeof(ExistingNativeWrapper),nameof(ExistingNativeWrapper.Session)));
MPCompat_TechAdvancing.ScopedTech.Tribe = scopedFaction;

var propsType=vp.GetType("VisualProgression.CompProperties_AgeLook",true);
var rowType=vp.GetType("VisualProgression.AgeLookRow",true);
var props=Activator.CreateInstance(propsType);
var rowList=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(rowType));
var styleA=new ThingStyleDef{defName="ProbeTribal"};
var styleB=new ThingStyleDef{defName="ProbeIndustrial"};
object Row(TechLevel max,ThingStyleDef style){var row=Activator.CreateInstance(rowType);AccessTools.Field(rowType,"upToAge").SetValue(row,max);AccessTools.Field(rowType,"style").SetValue(row,style);return row;}
rowList.Add(Row(TechLevel.Neolithic,styleA));rowList.Add(Row(TechLevel.Industrial,styleB));
AccessTools.Field(propsType,"looks").SetValue(props,rowList);
var lookup=AccessTools.Method(propsType,"LookFor",new[]{typeof(Faction)});


// Real ThingWithComps with vanilla CompStyleable + VP's actual CompAgeLook.
// Verify a commodity made by each colony keeps historical style and pile policy.
var commodity=new ThingDef {defName="ProbeCommodity",thingClass=typeof(ThingWithComps),stackLimit=75,
    comps=new List<CompProperties>{(CompProperties)props,new CompProperties_Styleable()}};
ThingWithComps Item()
{
    var t=new ThingWithComps{def=commodity,stackCount=1};
    t.InitializeComps();
    return t;
}
var compType=vp.GetType("VisualProgression.CompAgeLook",true);
ThingComp Look(ThingWithComps thing)=>thing.AllComps.First(compType.IsInstanceOfType);
var stamp=AccessTools.Method(compType,"ApplyLookForFactionAge");
var baselineItem=Item();
stamp.Invoke(Look(baselineItem),new object[]{scopedFaction});
Check(baselineItem.StyleDef==styleB,"reproduced native item using shared industrial level");
var blueType=vp.GetType("VisualProgression.BuildingPreviewLookHooks+BlueprintLook",true);
var blueHook=AccessTools.Method(blueType,"Postfix");
Blueprint_Build Blueprint(Faction faction)
{
    var t=new Blueprint_Build{def=commodity,stackCount=1};
    AccessTools.Field(typeof(Thing),"factionInt").SetValue(t,faction);
    t.InitializeComps();
    return t;
}
var originalBlueprint=Blueprint(scopedFaction);
blueHook.Invoke(null,new object[]{commodity,originalBlueprint});
Check(originalBlueprint.StyleDef==styleB,"reproduced native blueprint using shared industrial level");
Check(TechLook.Install(vp),"real VP faction-to-age and blueprint reads bind optional bridge contract");
Check(ReferenceEquals(lookup.Invoke(props,new object[]{scopedFaction}),styleA),"same shared def, scoped tribe receives original tribal style row");
Check(ReferenceEquals(lookup.Invoke(props,new object[]{industry}),styleB),"other colony receives its native industrial row");
Check(CatalogLook.ResolveAge(true,false,scopedFaction,ref age)&&age==TechLevel.Neolithic,"global catalog takes local effective technology");
var correctedBlueprint=Blueprint(scopedFaction);
blueHook.Invoke(null,new object[]{commodity,correctedBlueprint});
Check(correctedBlueprint.StyleDef==styleA,"real blueprint patch chooses builder's scoped age");
var explicitBlueprint=Blueprint(scopedFaction);
var explicitStyle=new ThingStyleDef{defName="ProbeIdeologyStyle"};
explicitBlueprint.StyleDef=explicitStyle;
blueHook.Invoke(null,new object[]{commodity,explicitBlueprint});
Check(explicitBlueprint.StyleDef==explicitStyle,"explicit non-age blueprint style is retained");
var old=Item(); var newer=Item(); var otherOld=Item();
stamp.Invoke(Look(old),new object[]{scopedFaction});
stamp.Invoke(Look(newer),new object[]{industry});
stamp.Invoke(Look(otherOld),new object[]{scopedFaction});
Check(old.StyleDef==styleA&&newer.StyleDef==styleB,"real VP stamps distinct styles with actual vanilla style comps");
Check(!Look(old).AllowStackWith(newer)&&Look(old).AllowStackWith(otherOld),"native style pile segregation retained");
stamp.Invoke(Look(old),new object[]{industry});
Check(old.StyleDef==styleA,"transfer/production re-entry cannot overwrite existing historical style");
var piece=Item(); Look(old).PostSplitOff(piece);
Check(piece.StyleDef==styleA,"real pile split inherits historical style");
DefDatabase<ThingStyleDef>.Add(styleA); DefDatabase<ThingStyleDef>.Add(styleB);
api.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(ExistingNativeWrapper),nameof(ExistingNativeWrapper.OfflinePref)));
var fixture=Path.Combine(Path.GetTempPath(),"vp-style-"+Guid.NewGuid().ToString("N")+".xml");
try
{
    var saved=old.GetComp<CompStyleable>();
    Scribe.saver.InitSaving(fixture,"probe");
    saved.PostExposeData(); Scribe.saver.FinalizeSaving();
    var restored=Item().GetComp<CompStyleable>();
    Scribe.loader.InitLoading(fixture); restored.PostExposeData(); Scribe.loader.FinalizeLoading();
    Check(restored.styleDef==styleA,"real vanilla style Scribe round-trip retains original age");
}
finally
{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(fixture))File.Delete(fixture);
}
new Harmony(TechLook.HarmonyId).UnpatchAll(TechLook.HarmonyId);
api.UnpatchAll("isolated.vp.session");

new Harmony(ProductionIsolation.HarmonyId).UnpatchAll(ProductionIsolation.HarmonyId);
Check(!Enter(),"rollback restored original prefix; starts clear");
Check(ThreadPrior(),"rollback restores original behavior");
Exit(false);
Console.WriteLine("All Visual Progression probes passed.");

public static class ExistingNativeWrapper
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static void Run(Action operation) => operation();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static void LateRun(Action operation) => operation();
    public static bool Session(ref bool __result){__result=true; return false;}
    public static bool OfflinePref(ref bool __result){__result=false; return false;}
}
namespace MPCompat_TechAdvancing
{
    public static class ScopedTech
    {
        public static Faction Tribe;
        public static TechLevel EffectiveLevel(Faction faction) => faction==Tribe ? TechLevel.Neolithic : faction?.def?.techLevel??TechLevel.Undefined;
    }
}
