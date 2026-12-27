using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
var repo = Directory.GetParent(Path.TrimEndingDirectorySeparator(root))!.FullName;
var game = Environment.GetEnvironmentVariable("RW_GAME")!;
var ws = Environment.GetEnvironmentVariable("RW_WS")!;
AssemblyLoadContext.Default.Resolving += (ctx, name) =>
    File.Exists(Path.Combine(game,name.Name+".dll")) ? ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")) : null;
int count=0;
void Check(bool ok,string label) { if(!ok) throw new Exception(label); count++; Console.WriteLine("OK "+label); }
Type Mod(string mod,string type) => Assembly.LoadFrom(Path.Combine(repo,mod,"Assemblies",mod+".dll")).GetType(type,true)!;
var sandbox=new Harmony("isolated.synthriada.probe");
void Prefix(MethodBase method, string stub, int priority = Priority.Normal) =>
    sandbox.Patch(method, prefix: new HarmonyMethod(typeof(Stubs), stub) { priority = priority });
MethodInfo Api(string name, params Type[] parameters) => AccessTools.Method(typeof(Multiplayer), name,
    parameters.Length == 0 ? null : parameters);
foreach (var prop in new[] { "Available", "InSession", "IsHost" })
    Prefix(AccessTools.PropertyGetter(typeof(Multiplayer), prop), nameof(Stubs.MultiplayerFlag));
Prefix(AccessTools.PropertyGetter(typeof(Multiplayer), "HostApiVersion"), nameof(Stubs.CurrentApi));
Prefix(Api("RegisterAction", typeof(Type), typeof(string), typeof(int), typeof(ActionPolicy)), nameof(Stubs.Register));
Prefix(Api("RegisterWindowRule"), nameof(Stubs.WindowRule));
Prefix(Api("RegisterCompatibilityFor"), nameof(Stubs.Compatibility));
Prefix(Api("Player", typeof(int)), nameof(Stubs.Player));
Prefix(AccessTools.PropertyGetter(typeof(Multiplayer), "CurrentPlayer"), nameof(Stubs.CurrentPlayer));
Prefix(Api("CanControl"), nameof(Stubs.CanControl));
Prefix(Api("ThingColony"), nameof(Stubs.ThingColony));
Prefix(Api("ColonyScope"), nameof(Stubs.ColonyScope));
Prefix(Api("MessagesFor"), nameof(Stubs.MessagesFor));
Prefix(Api("RequestAction"), nameof(Stubs.RequestAction));
Prefix(AccessTools.Method(typeof(Log), "Error", new[] { typeof(string) }), nameof(Stubs.LogError));
Prefix(AccessTools.Method(typeof(Log), "Message", new[] { typeof(string) }), nameof(Stubs.IgnoreLog));
Assembly.LoadFrom(Path.Combine(ws,"3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(ws,"3819799478/1.7/Assemblies/DMS.dll"));
Assembly.LoadFrom(Path.Combine(ws,"3498575851/1.7/Assemblies/Fortified.dll"));
Assembly.LoadFrom(Path.Combine(ws,"3352894993/1.7/Assemblies/Exosuit.dll"));
var dmsr=Assembly.LoadFrom(Path.Combine(ws,"3835512735/1.7/Assemblies/DMSSR.dll"));
const string modName = "MPCompat_SynthriadaGeneFarm";
const string harmonyId = "mpcompat.synthriadagenefarm";
var farm = dmsr.GetType("DMSSR.Gene.Comp_DMSGeneFarmOperations", true)!;
var abort = AccessTools.DeclaredMethod(farm, "AbortOperation");
var farmComp = (ThingComp)RuntimeHelpers.GetUninitializedObject(farm);
farmComp.parent = (ThingWithComps)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
Prefix(AccessTools.PropertyGetter(typeof(Thing), "Spawned"), nameof(Stubs.Spawned));
Prefix(AccessTools.PropertyGetter(typeof(Thing), "Faction"), nameof(Stubs.Faction));
Prefix(AccessTools.PropertyGetter(farm, "Busy"), nameof(Stubs.Busy));
var colonyRules = AccessTools.PropertyGetter("ColonyTogether.OwnershipContext:Rules");
sandbox.Patch(colonyRules, prefix: new HarmonyMethod(
    AccessTools.Method(typeof(Stubs), nameof(Stubs.OwnershipRules)).MakeGenericMethod(colonyRules.ReturnType)));
Prefix(AccessTools.PropertyGetter(colonyRules.ReturnType, "Active"), nameof(Stubs.RulesActive));
Prefix(abort, nameof(Stubs.NativeAbort), Priority.Last);
Prefix(AccessTools.PropertyGetter(typeof(Building_GeneAssembler), "ConnectedFacilities"), nameof(Stubs.ConnectedFacilities));
Prefix(AccessTools.PropertyGetter(typeof(Pawn), "Dead"), nameof(Stubs.PawnAlive));

bool HasModulePatch(MethodBase method) => Harmony.GetPatchInfo(method)?.Owners.Contains(harmonyId) == true;
bool RunAbort(MethodInfo action) => (bool)action.Invoke(null,
    new object[] { farmComp, "AbortOperation", Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>() })!;
Stubs.Available = true;
Stubs.InSession = true;
Stubs.IsHost = true;
Stubs.Info = Stubs.MakePlayer(false);
foreach (var (scenario, reply, refuseWindow, failCompatibility, windowsVisited, failure) in new[]
{
    ("empty action result", "", 0, false, 0, "Operate action"),
    ("refused action", "ReFuSeD|probe refusal", 0, false, 0, "Operate action"),
    ("refused window rule", "applied|probe", 2, false, 2, "Local rule"),
    ("late registration exception", "applied|probe", 0, true, 3, "injected compatibility failure"),
})
{
    Stubs.ActionResult = reply;
    Stubs.RefuseWindow = refuseWindow;
    Stubs.FailCompatibility = failCompatibility;
    Stubs.WindowsSeen = 0;
    Stubs.LastError = null;
    Stubs.CapturedOperate = null;
    Stubs.OnRegister = method =>
    {
        Stubs.RpcRanDuringRegistration = RunAbort(method);
        Stubs.PatchesReadyAtRegistration = HasModulePatch(abort);
    };
    var isolated = new AssemblyLoadContext(scenario);
    var candidate = isolated.LoadFromAssemblyPath(Path.Combine(repo, modName, "Assemblies", modName + ".dll"))
        .GetType(modName + ".Startup", true)!;
    var effectCounts = Stubs.EffectCounts;
    RuntimeHelpers.RunClassConstructor(candidate.TypeHandle);
    Check(Stubs.CapturedOperate != null && !Stubs.RpcRanDuringRegistration && Stubs.PatchesReadyAtRegistration,
        scenario + " keeps captured RPC inert while hooks are installed");
    Check(Stubs.WindowsSeen == windowsVisited && Stubs.LastError?.Contains(failure) == true,
        scenario + " reaches the expected failure");
    Check(!Harmony.GetAllPatchedMethods().Any(HasModulePatch), scenario + " removes partial module hooks");
    Check(!RunAbort(Stubs.CapturedOperate!) && Stubs.EffectCounts == effectCounts,
        scenario + " keeps captured RPC inert with no authorization, relay, message or native abort");
}
Stubs.FailCompatibility = false;
Stubs.RefuseWindow = 0;
Stubs.ActionResult = "applied|probe";
Stubs.WindowsSeen = 0;
Stubs.LastError = null;
Stubs.OnRegister = null;
Type shim = Mod(modName, modName + ".Startup");
RuntimeHelpers.RunClassConstructor(shim.TypeHandle);
Check(Stubs.LastError == null && Stubs.WindowsSeen == 3 && HasModulePatch(abort), "complete installation commits relay");
var authenticatedAbort = Stubs.CapturedOperate!;
var before = Stubs.EffectCounts;
Check(RunAbort(authenticatedAbort) && Stubs.MessageScopes == before.messages + 1 &&
    Stubs.NativeAborts == before.aborts + 1 && Stubs.CheckedControlPlayer == 7 && Stubs.LastMessagePlayer == 7,
    "authorized host action scopes messages to the authenticated player and reaches native abort once");
before = Stubs.EffectCounts;
Stubs.Info = Stubs.MakePlayer(true);
Check(!RunAbort(authenticatedAbort), "host rejects a spectator");
Stubs.Info = Stubs.MakePlayer(false);
Stubs.ControlAllowed = false;
Check(!RunAbort(authenticatedAbort), "host rejects a player who cannot control the farm");
Stubs.ControlAllowed = true;
Check(Stubs.MessageScopes == before.messages && Stubs.NativeAborts == before.aborts,
    "unauthorized host actions have no message or native abort side effects");
MethodInfo Method(string name)=>AccessTools.Method(shim,name);
Check((bool)Method("Bind").Invoke(null,null)!,"Installed Synthriada and CT binding");
bool Group(int owner,int other,bool separated)=>(bool)Method("SameGroup").Invoke(null,new object[]{owner,other,separated})!;
Check(Group(1,1,true),"same colony");
Check(!Group(1,2,true),"different colony");
Check(!Group(0,0,true),"unknown owner fails closed");
Check(!Group(1,-1,true),"unowned stack fails closed");
Check(Group(1,2,false),"normal multiplayer not restricted");
bool Vector(string[] a)=>(bool)Method("ValidVector").Invoke(null,new object[]{a})!;
Check(Vector(Array.Empty<string>()),"empty optional argument");
Check(!Vector(null),"null rejected");
Check(!Vector(new string[]{""}),"blank token rejected");
Check(!Vector(new[]{"a","a"}),"duplicate token rejected");
Check(!Vector(Enumerable.Range(0,129).Select(i=>i.ToString()).ToArray()),"vector size bound");
Check(!Vector(new[]{new string('x',2049)}),"token size bound");
(string pack,string[] genes,bool whole) Parse(string text,bool expected)
{
    object[] args={text,null,null,false};
    Check((bool)Method("ParseSelection").Invoke(null,args)! == expected,"descriptor "+text+" expected "+expected);
    return ((string)args[1],(string[])args[2],(bool)args[3]);
}
var p=Parse("Genepack42|*",true);
Check(p.pack=="Genepack42" && p.whole && p.genes.Length==0,"whole pack token disposition");
p=Parse("Genepack42|Gene1,Gene2",true);
Check(p.pack=="Genepack42" && !p.whole && p.genes.SequenceEqual(new[]{"Gene1","Gene2"}),"partial pack roundtrip");
Parse("Genepack42|",false);
Parse("|Gene1",false);
Parse("Genepack42|Gene1,Gene1",false);
Parse("Genepack42|Gene1|Gene2",false);
Parse("Genepack42|*,Gene2",false);
Parse("Genepack42",false);
// Ensure actual native hooks accept Harmony's argument/return types, not only reflection names.
foreach (var name in new[]{"theft","strip","copy","mutate","rebuild"})
{
    var m=(MethodInfo)AccessTools.Field(shim,name).GetValue(null)!;
    Check(HasModulePatch(m),"Harmony actual operation "+name);
}
foreach (var name in new[] { "AbortOperation", "CompTick", "TryPayOperationCost", "GetUsableGenepacks",
    "GetConnectedOccupants", "IsSourcePackSelectionAvailable", "TryConsumePack" })
    Check(HasModulePatch(AccessTools.DeclaredMethod(farm, name)), "Harmony actual farm " + name);
var stack=AccessTools.DeclaredMethod(dmsr.GetType("DMSSR.Gene.GeneOperationCost",true),"AvailableStacks");
Check(HasModulePatch(stack),"Harmony cost iterator returns compatible IEnumerable");
foreach(var name in new[]{"Window_DMSGeneOperation","Window_DMSGeneRebuildSetup"})
{
    var t=dmsr.GetType("DMSSR.Gene."+name,true);
    Check(AccessTools.Field(t,"comp")!.FieldType==farm,"window farm field "+name);
    var m=AccessTools.DeclaredMethod(t,"DoWindowContents",new[]{typeof(UnityEngine.Rect)});
    Check(HasModulePatch(m),"Harmony window "+name);
}
Stubs.IsHost = false;
object[] tickArgs={farmComp,null};
Check(!(bool)Method("TickScope").Invoke(null,tickArgs)!,"guest cannot execute gameplay tick");
Check(!RunAbort(authenticatedAbort),"guest cannot execute host action");
Stubs.InSession=false;
before = Stubs.EffectCounts;
Stubs.IsHost = true;
Check(!RunAbort(authenticatedAbort) && Stubs.EffectCounts == before, "singleplayer RPC is inert");
Check((bool)Method("AbortPrefix").Invoke(null,new object[]{farmComp})!,"singleplayer original abort");
Check((bool)Method("TickScope").Invoke(null,tickArgs)! && tickArgs[1] == null,"singleplayer original tick without scope");
// Run the installed farm's read paths against real containers and linked pods.
var buildingType = dmsr.GetType("DMSSR.Gene.Building_DMSGeneFarm", true)!;
var podType = dmsr.GetType("DMSSR.Gene.Building_DMSGeneFittingPod", true)!;
var building = (ThingWithComps)RuntimeHelpers.GetUninitializedObject(buildingType);
var projectionComp = (ThingComp)RuntimeHelpers.GetUninitializedObject(farm);
projectionComp.parent = building;
var compsField = AccessTools.Field(typeof(ThingWithComps), "comps");
var geneSetField = AccessTools.Field(typeof(GeneSetHolderBase), "geneSet");
var podContainerField = AccessTools.Field(podType, "innerContainer");

var fixtureDef = new ThingDef();
int thingId = 0;
void Assign(Thing thing, int owner)
{
    thing.def = fixtureDef;
    thing.thingIDNumber = ++thingId;
    Stubs.OwnerGroups[thing] = owner;
}
CompGenepackContainer Container(ThingWithComps holder, int owner, bool powered = true)
{
    Assign(holder, owner);
    var container = new CompGenepackContainer { parent = holder };
    container.innerContainer = new ThingOwner<Thing>(container);
    var components = new List<ThingComp> { container };
    if (!powered)
        components.Add(new CompPowerTrader { parent = holder });
    compsField.SetValue(holder, components);
    return container;
}
void StoredPack(CompGenepackContainer container, int owner, params GeneDef[] genes)
{
    var pack = (Genepack)RuntimeHelpers.GetUninitializedObject(typeof(Genepack));
    var geneSet = new GeneSet();
    geneSet.GenesListForReading.AddRange(genes);
    geneSetField.SetValue(pack, geneSet);
    pack.holdingOwner = container.innerContainer;
    ((ThingOwner<Thing>)container.innerContainer).InnerListForReading.Add(pack);
    Assign(pack, owner);
}
Thing Pod(int owner, Pawn occupant = null)
{
    var pod = (Thing)RuntimeHelpers.GetUninitializedObject(podType);
    Assign(pod, owner);
    var storage = new ThingOwner<Pawn>((IThingHolder)pod);
    podContainerField.SetValue(pod, storage);
    if (occupant != null)
    {
        storage.InnerListForReading.Add(occupant);
        occupant.holdingOwner = storage;
    }
    return pod;
}
Pawn Subject(int owner)
{
    var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
    Assign(pawn, owner);
    return pawn;
}

var selfHolder = Container(building, 2);
var ownBank = new ThingWithComps();
var foreignBank = new ThingWithComps();
var unpoweredBank = new ThingWithComps();
var ownHolder = Container(ownBank, 2);
var foreignHolder = Container(foreignBank, 3);
var unpoweredHolder = Container(unpoweredBank, 2, powered: false);
var sameGene = new GeneDef();
var inheritedOwnerGene = new GeneDef();
var foreignPackGene = new GeneDef();
var foreignHolderGene = new GeneDef();
var unpoweredGene = new GeneDef();
StoredPack(selfHolder, 2, sameGene, sameGene);
StoredPack(ownHolder, 0, sameGene, inheritedOwnerGene);
StoredPack(ownHolder, 3, foreignPackGene);
StoredPack(foreignHolder, 2, foreignHolderGene);
StoredPack(unpoweredHolder, 2, unpoweredGene);

var ownSubject = Subject(2);
var ownSubjectInForeignPod = Subject(2);
var foreignSubjectInOwnPod = Subject(3);
var ownPod = Pod(2, ownSubject);
var foreignPod = Pod(3, ownSubjectInForeignPod);
var ownPodWithForeignSubject = Pod(2, foreignSubjectInOwnPod);
var ownEmptyPod = Pod(2);
Stubs.Facilities = new List<Thing>
{
    ownBank, foreignBank, unpoweredBank, ownPod, foreignPod, ownPodWithForeignSubject, ownEmptyPod
};
var storedGenes = AccessTools.DeclaredMethod(farm, "GetStoredGenes");
var pods = AccessTools.DeclaredMethod(buildingType, "ConnectedPods");
var occupants = AccessTools.DeclaredMethod(farm, "GetConnectedOccupants");
var complexityPods = AccessTools.DeclaredMethod(buildingType, "ConnectedPodCountForComplexity");
List<GeneDef> Stored() => (List<GeneDef>)storedGenes.Invoke(projectionComp, null)!;
IEnumerable<Thing> Pods() => (IEnumerable<Thing>)pods.Invoke(building, new object[] { true })!;
List<Pawn> Occupants() => (List<Pawn>)occupants.Invoke(projectionComp, null)!;
Check(HasModulePatch(storedGenes) && HasModulePatch(pods), "Harmony stored genes and connected pods");
Stubs.InSession = true;
Check(Stored().SequenceEqual(new[] { sameGene, sameGene, inheritedOwnerGene }),
    "separated score reads only owned powered packs in owned holders with native aggregation");
Check(Pods().SequenceEqual(new[] { ownPod, ownPodWithForeignSubject }),
    "separated farm excludes occupied foreign pod");
Check(Occupants().SequenceEqual(new[] { ownSubject }),
    "separated farm excludes both own pawn in foreign pod and foreign pawn in own pod");
Check((int)complexityPods.Invoke(building, null)! == 3,
    "separated complexity counts own empty pod and excludes foreign pod");
var nativeGenes = new[] { sameGene, sameGene, inheritedOwnerGene, foreignPackGene, foreignHolderGene };
var nativePawns = new[] { ownSubject, ownSubjectInForeignPod, foreignSubjectInOwnPod };
Stubs.Rules = RuntimeHelpers.GetUninitializedObject(colonyRules.ReturnType);
Check(Stored().SequenceEqual(nativeGenes) && Occupants().SequenceEqual(nativePawns),
    "shared multiplayer keeps native powered gene and occupant projections");
Stubs.Rules = null;
Stubs.InSession = false;
Check(Stored().SequenceEqual(nativeGenes) && Occupants().SequenceEqual(nativePawns),
    "singleplayer keeps native powered gene and occupant projections");

Stubs.Available = false;
var dms=Mod("MPCompat_DeadManSwitch","MPCompat_DeadManSwitch.DmsGameplaySync");
Check((bool)AccessTools.Method(dms,"InstallExtraditionSync").Invoke(null,new object[]{sandbox})!,"DMS extradition installs with API stub");
foreach(var key in new[]{"questForPlayer","questScope","separateQuestActive"})
    Check(AccessTools.Field(dms,key).GetValue(null)!=null,"DMS actual native quest binding "+key);
// Exercise the original DMS RPC gate with an authenticated API fixture.
Stubs.InSession=true; Stubs.IsHost=true;
var quest=(Quest)RuntimeHelpers.GetUninitializedObject(typeof(Quest));
var decide=AccessTools.Method(dms,"DmsDeviantExtraditionAction");
AccessTools.Field(dms,"questForPlayer").SetValue(null,typeof(Stubs).GetMethod(nameof(Stubs.QuestForPlayer)));
Stubs.Info=null;
Check(!(bool)decide.Invoke(null,new object[]{quest,true})!,"DMS rejects unknown player before quest access");
Stubs.Info=Stubs.MakePlayer(true);
Check(!(bool)decide.Invoke(null,new object[]{quest,true})!,"DMS rejects spectator before quest access");
Stubs.Info=Stubs.MakePlayer(false);
Check(!(bool)decide.Invoke(null,new object[]{quest,true})!,"DMS rejects another colony's quest before accessing parts");
Check(Stubs.CheckedPlayer==7,"DMS passes authenticated slot to native quest ownership method");
Console.WriteLine("PASS "+count+" checks. No live multiplayer session launched.");

internal static class Stubs
{
    internal static bool Available;
    internal static bool InSession;
    internal static bool IsHost;
    internal static int CheckedPlayer;
    internal static MpPlayer Info;
    internal static string ActionResult;
    internal static int RefuseWindow;
    internal static bool FailCompatibility;
    internal static int WindowsSeen;
    internal static MethodInfo CapturedOperate;
    internal static Action<MethodInfo> OnRegister;
    internal static bool RpcRanDuringRegistration;
    internal static bool PatchesReadyAtRegistration;
    internal static string LastError;
    internal static bool ControlAllowed = true;
    internal static int CheckedControlPlayer;
    internal static int LastMessagePlayer;
    internal static int PlayerLookups;
    internal static int MessageScopes;
    internal static int NativeAborts;
    internal static int Requests;
    internal static (int players, int messages, int aborts, int requests) EffectCounts =>
        (PlayerLookups, MessageScopes, NativeAborts, Requests);

    public static bool CurrentPlayer(ref int __result) { __result = 7; return false; }
    public static bool CurrentApi(ref int __result) { __result = 11; return false; }
    public static bool Player(ref MpPlayer __result) { PlayerLookups++; __result = Info; return false; }
    public static bool CanControl(int __0, ref bool __result) { CheckedControlPlayer = __0; __result = ControlAllowed; return false; }
    internal static readonly Dictionary<Thing, int> OwnerGroups = new();
    internal static object Rules;
    internal static List<Thing> Facilities;
    public static bool ThingColony(object __0, ref int __result)
    {
        __result = __0 is Thing thing && OwnerGroups.TryGetValue(thing, out int owner) ? owner : 2;
        return false;
    }
    public static bool ConnectedFacilities(ref List<Thing> __result) { __result = Facilities; return false; }
    public static bool PawnAlive(ref bool __result) { __result = false; return false; }
    public static bool ColonyScope(ref IDisposable __result) { __result = null; return false; }
    public static bool MessagesFor(int __0, ref IDisposable __result)
    {
        MessageScopes++;
        LastMessagePlayer = __0;
        __result = null;
        return false;
    }
    public static bool RequestAction() { Requests++; return false; }
    public static bool Spawned(ref bool __result) { __result = true; return false; }
    public static bool Faction(ref Faction __result)
    {
        __result = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
        return false;
    }
    public static bool Busy(ref bool __result) { __result = true; return false; }
    public static bool OwnershipRules<T>(ref T __result) { __result = (T)Rules; return false; }
    public static bool RulesActive(ref bool __result) { __result = false; return false; }
    public static bool NativeAbort() { NativeAborts++; return false; }
    public static bool IgnoreLog() => false;
    public static bool LogError(string __0) { LastError = __0; return false; }
    public static MpPlayer MakePlayer(bool spectator)=>(MpPlayer)Activator.CreateInstance(typeof(MpPlayer),BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{7,"probe",0,false,spectator,true,2},null)!;
    public static bool QuestForPlayer(Quest _,int player){CheckedPlayer=player;return false;}
    public static bool Register(Type __0, string __1, ref string __result)
    {
        if (__1 == "Operate")
        {
            CapturedOperate = AccessTools.Method(__0, __1);
            OnRegister?.Invoke(CapturedOperate);
        }
        __result = ActionResult;
        return false;
    }
    public static bool WindowRule(ref string __result)
    {
        WindowsSeen++;
        __result = WindowsSeen == RefuseWindow ? "refused|probe refusal" : "applied|local";
        return false;
    }
    public static bool Compatibility(ref string __result)
    {
        if (FailCompatibility)
            throw new InvalidOperationException("injected compatibility failure");
        __result = "applied|support";
        return false;
    }
    public static bool MultiplayerFlag(MethodBase __originalMethod,ref bool __result)
    {
        __result = __originalMethod.Name switch
        {
            "get_Available" => Available,
            "get_InSession" => InSession,
            "get_IsHost" => IsHost,
            _ => throw new InvalidOperationException(__originalMethod.Name),
        };
        return false;
    }
}
