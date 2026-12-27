using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_ProgressionAgriculture;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("RW_GAME missing");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("RW_WS missing");
AssemblyLoadContext.Default.Resolving += (ctx, name) =>
    File.Exists(Path.Combine(game,name.Name+".dll")) ? ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")) : null;
void Check(bool ok, string description){ if(!ok) throw new Exception(description); Console.WriteLine("OK "+description); }
var shim = new Harmony("isolated.agriculture.probe");
shim.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.Available)), prefix: new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
shim.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"), prefix: new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
var pa = Assembly.LoadFrom(Path.Combine(ws,"3418017359","1.6","Assemblies","ProgressionAgriculture.dll"));
var ct = Assembly.LoadFrom(Path.Combine(ws,"3825809806","Assemblies","ColonyTogether.Prototype.dll"));
var startup=typeof(Startup);
var bind = AccessTools.Method(startup,"Bind");
Check((bool)bind.Invoke(null,null),"live 1.7 ownership and installed Agriculture fields bind");
var cropComp = pa.GetType("ProgressionAgriculture.GameComponent_UnlockedCrops",true);
var bundleComp = pa.GetType("ProgressionAgriculture.CompUnlockCrop",true);
var driverType = pa.GetType("ProgressionAgriculture.JobDriver_UnlockCrop",true);
Check(AccessTools.Method(cropComp,"IsCropUnlocked",new[]{typeof(ThingDef)}) != null
    && AccessTools.Method(cropComp,"UnlockCrop",new[]{typeof(ThingDef)}) != null
    && AccessTools.Method(cropComp,"UnlockAllCrops",Type.EmptyTypes)!=null
    && AccessTools.Method(bundleComp,"Unlock",Type.EmptyTypes)!=null
    && AccessTools.DeclaredMethod(bundleComp,"CompFloatMenuOptions",new[]{typeof(Pawn)})?.ReturnType==typeof(IEnumerable<FloatMenuOption>)
    && AccessTools.DeclaredMethod(driverType,"MakeNewToils",Type.EmptyTypes)?.ReturnType==typeof(IEnumerable<Toil>),
    "real seed-opening, query and float-menu targets");
Check(AccessTools.Method(typeof(PlantUtility),nameof(PlantUtility.CanSowOnGrower),new[]{typeof(ThingDef),typeof(object)})!=null
    && AccessTools.Method(typeof(PlantUtility),nameof(PlantUtility.ValidPlantTypesForGrowers),new[]{typeof(List<IPlantToGrowSettable>)})?.ReturnType==typeof(IEnumerable<ThingDef>)
    && AccessTools.Method(typeof(Command_SetPlantToGrow),nameof(Command_SetPlantToGrow.IsPlantAvailable),new[]{typeof(ThingDef),typeof(Map)})!=null
    && AccessTools.Method(typeof(RecipeDef),"AvailableOnNow",new[]{typeof(Thing),typeof(BodyPartRecord)})!=null,
    "real 1.7 plant-picker and recipe targets");
var growers=typeof(IPlantToGrowSettable).Assembly.GetTypes().Where(t=>t!=typeof(IPlantToGrowSettable)&&typeof(IPlantToGrowSettable).IsAssignableFrom(t))
    .Select(t=>AccessTools.DeclaredMethod(t,"GetPlantDefToGrow",Type.EmptyTypes)).Where(m=>m!=null&&!m.IsAbstract&&!m.IsStatic).ToArray();
Check(growers.Length>=2,"vanilla crop grower targets ("+growers.Length+")");
var record=AccessTools.Method(typeof(CropUnlockStore),"RecordUnlock");
var state=new CropUnlockStore(null); var rice=new ThingDef{defName="ProbeRice"};var potato=new ThingDef{defName="ProbePotato"};
bool Unlock(int group,ThingDef def)=>(bool)record.Invoke(state,new object[]{group,def});
Check(Unlock(101,rice)&&state.Has(101,rice),"opening unlocks owner group");
Check(!state.Has(202,rice)&&!state.Has(0,rice),"foreign/unowned group does not inherit");
Check(!Unlock(101,rice),"duplicate opening does not consume second bundle");
Check(Unlock(202,rice)&&state.Has(202,rice),"other group can independently unlock same seed");
Check(Unlock(202,potato)&&!state.Has(101,potato),"independent crop lists");
Check(!Unlock(0,potato)&&!Unlock(-2,rice)&&!Unlock(101,null),"reject unknown group or null crop");
// Real Verse Scribe round-trip in this isolated test process. No game save is opened.
DefDatabase<ThingDef>.Add(rice);
DefDatabase<ThingDef>.Add(potato);
string fixture=Path.Combine(Path.GetTempPath(),"agriculture-probe-"+Guid.NewGuid().ToString("N")+".xml");
try
{
    var saving=state;
    Scribe.saver.InitSaving(fixture,"probe");
    Scribe_Deep.Look(ref saving,"store",new object[]{null});
    Scribe.saver.FinalizeSaving();
    Check(File.Exists(fixture),"Verse wrote isolated group save");
    CropUnlockStore restored=null;
    Scribe.loader.InitLoading(fixture);
    Scribe_Deep.Look(ref restored,"store",new object[]{null});
    Scribe.loader.FinalizeLoading();
    Check(restored!=null&&restored.Has(101,rice)&&restored.Has(202,rice)&&restored.Has(202,potato)&&!restored.Has(101,potato),"Verse Scribe round-trip preserves independent groups");
}
finally
{
    if(Scribe.mode!=LoadSaveMode.Inactive)Scribe.ForceStop();
    if(File.Exists(fixture))File.Delete(fixture);
}

var scopeField=AccessTools.Field(startup,"scopedGroup");
var groupsField=AccessTools.Field(startup,"selectedGroups");
var pawnField=AccessTools.Field(startup,"openingPawn");
var wrapList=AccessTools.Method(startup,"WrapList");
IEnumerable<ThingDef> Source(){ Check(((int[])groupsField.GetValue(null)).SequenceEqual(new[]{101,202}),"deferred list queried with selected groups");yield return rice;throw new InvalidOperationException("intentional"); }
groupsField.SetValue(null,new[]{303});
using(var enumerator=((IEnumerable<ThingDef>)wrapList.Invoke(null,new object[]{Source(),new[]{101,202}})).GetEnumerator())
{
    Check(enumerator.MoveNext()&&ReferenceEquals(enumerator.Current,rice),"deferred result preserved");
    Check(((int[])groupsField.GetValue(null)).SequenceEqual(new[]{303}),"deferred scope restored before yield");
    try{enumerator.MoveNext();throw new Exception("missing test exception");}catch(InvalidOperationException){}
    Check(((int[])groupsField.GetValue(null)).SequenceEqual(new[]{303}),"deferred scope restored on exception");
}
IEnumerable<FloatMenuOption> Menu(){Check((int)scopeField.GetValue(null)==202,"float menu uses opening pawn owner");yield return null;}
scopeField.SetValue(null,101);
Check(((IEnumerable<FloatMenuOption>)AccessTools.Method(startup,"WrapMenu").Invoke(null,new object[]{Menu(),202})).Count()==1,"float menu enumerable preserved");
Check((int)scopeField.GetValue(null)==101,"float scope restored");
var driver=(JobDriver)RuntimeHelpers.GetUninitializedObject(driverType);
var actor=(Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
driver.pawn=actor;
var toil=(Toil)RuntimeHelpers.GetUninitializedObject(typeof(Toil));
toil.initAction=()=>{Check(ReferenceEquals(pawnField.GetValue(null),actor),"actual unlock toil sees actor");throw new InvalidOperationException("intentional");};
var wrapped=((IEnumerable<Toil>)AccessTools.Method(startup,"WrapToils").Invoke(null,new object[]{driver,new[]{toil}})).Single();
try{wrapped.initAction();throw new Exception("missing test exception");}catch(InvalidOperationException){}
Check(pawnField.GetValue(null)==null,"unlock actor scope restored on exception");
Console.WriteLine("PASS isolated agriculture checks (no game or multiplayer session launched)");
public static class Stubs{public static bool Offline(ref bool __result){__result=false;return false;}}
