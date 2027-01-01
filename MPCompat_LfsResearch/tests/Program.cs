using System.Collections;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_LfsResearch;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var gameDir = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME to the RimWorld installation directory.");
var workshop = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS to the RimWorld Workshop content directory.");
string Mod(string id, string path) => Path.Combine(workshop, id, path);
string lfsDir = Mod("3856674104", "Versions/1.7/Assemblies");
string coreDir = Mod("3832843406", "Versions/1.7/Assemblies");
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    foreach (string dir in new[] { gameDir, lfsDir, coreDir })
    {
        string path = Path.Combine(dir, name.Name + ".dll");
        if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
    }
    return name.Name.StartsWith("UnityEngine.", StringComparison.Ordinal) ? UnityFacade(context, name) : null;
};
var ct = Assembly.LoadFrom(Mod("3825809806", "Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(coreDir, "UIRethemedCore.dll"));
var lfs = Assembly.LoadFrom(Path.Combine(lfsDir, "UIRethemedResearch.dll"));

int passed = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("OK " + description);
    passed++;
}

var harmony = new Harmony("isolated.lfs.research.queue");
void Stub(MethodBase method, string prefix) =>
    harmony.Patch(method, prefix: new HarmonyMethod(typeof(Stubs), prefix));

Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.Available)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.HostApiVersion)), nameof(Stubs.Version));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.InSession)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.IsHost)), nameof(Stubs.Host));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.CurrentPlayer)), nameof(Stubs.CurrentPlayer));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.LocalPlayer)), nameof(Stubs.CurrentPlayer));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.Player)), nameof(Stubs.Player));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RequestAction)), nameof(Stubs.Request));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.Supports), new[] { typeof(string) }), nameof(Stubs.Yes));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RegisterAction),
    new[] { typeof(Type), typeof(string), typeof(int), typeof(ActionPolicy) }), nameof(Stubs.Installed));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RegisterCompatibilityFor)), nameof(Stubs.Installed));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RegisterWindowRule)), nameof(Stubs.Installed));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.ColonyScope)), nameof(Stubs.Skip));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.SendNow)), nameof(Stubs.Yes));
Stub(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayerSilentFail)), nameof(Stubs.FactionOf));
Stub(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)), nameof(Stubs.FactionOf));
Stub(AccessTools.PropertyGetter(typeof(Find), nameof(Find.FactionManager)), nameof(Stubs.FactionManagerOf));
Stub(AccessTools.PropertyGetter(typeof(ResearchProjectDef), nameof(ResearchProjectDef.IsFinished)), nameof(Stubs.Unfinished));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Message), new[] { typeof(string) }), nameof(Stubs.Skip));
Stub(AccessTools.Method(typeof(Log), nameof(Log.Warning), new[] { typeof(string) }), nameof(Stubs.Skip));

var ownership = typeof(Startup).Assembly.GetType("MPCompat_LfsResearch.ResearchOwnership", throwOnError: true);
Stub(AccessTools.DeclaredMethod(ownership, "Data"), nameof(Stubs.Data));
var queueType = lfs.GetType("UIRethemed.Research.ResearchQueue", throwOnError: true);
var lines = lfs.GetType("UIRethemed.Research.ResearchLines", true);
var queueOf = AccessTools.PropertyGetter(queueType, "Of");
Stubs.ProjectsField = AccessTools.DeclaredField(queueType, "projects");
// Run real QueueActions.Add, ResearchQueue.Add, prerequisite traversal and list writes.
// Simulate eligible projects on the main line without starting a live research job.
Stub(AccessTools.DeclaredMethod(lines, "Of", new[] { typeof(ResearchProjectDef) }), nameof(Stubs.Skip));
Stub(AccessTools.DeclaredMethod(lines, "Runs", new[] { typeof(ResearchProjectDef) }), nameof(Stubs.Yes));
Stub(AccessTools.DeclaredMethod(typeof(ResearchManager), "IsCurrentProject", new[] { typeof(ResearchProjectDef) }), nameof(Stubs.Unfinished));
Stub(AccessTools.DeclaredMethod(queueType, "StartNextIfIdle"), nameof(Stubs.Skip));
Stub(AccessTools.DeclaredMethod(queueType, "Changed"), nameof(Stubs.Skip));
Stub(AccessTools.DeclaredMethod(lfs.GetType("UIRethemed.Research.ResearchData", throwOnError: true), "SetDirty",
    Type.EmptyTypes), nameof(Stubs.Skip));
RuntimeHelpers.RunClassConstructor(typeof(Startup).TypeHandle);
Check(Harmony.GetPatchInfo(queueOf)?.Postfixes.Any(p => p.owner == "mpcompat.lfs.research") == true,
    "compat installs the native research queue selector hook");

const int primaryId = 42;
const int secondaryId = 57;
const int primaryGroup = 4;
const int secondaryGroup = 8;
const int primarySlot = 5;
const int secondarySlot = 6;
var factionDef = new FactionDef { isPlayer = true };
var primary = new Faction { loadID = primaryId, def = factionDef };
var secondary = new Faction { loadID = secondaryId, def = factionDef };
Stubs.Factions = new FactionManager();
Stubs.Factions.AllFactionsListForReading.AddRange(new[] { primary, secondary });

var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
var primaryManager = new ResearchManager();
var secondaryManager = new ResearchManager();
game.researchManager = primaryManager;
Current.Game = game;
var store = new LfsResearchColonyQueues(game);
var primaryQueue = (GameComponent)Activator.CreateInstance(queueType, game);
game.components = new List<GameComponent> { store, primaryQueue };

var dataType = ct.GetType("ColonyTogether.SettlementData", throwOnError: true);
var siteType = ct.GetType("ColonyTogether.SettlementRecord", throwOnError: true);
var bankType = ct.GetType("ColonyTogether.ColonyResearchGame", throwOnError: true);
Stubs.Settlement = Activator.CreateInstance(dataType);
Stubs.ResearchBank = Activator.CreateInstance(bankType, game);
game.components.Add((GameComponent)Stubs.ResearchBank);
var members = (Dictionary<int, int>)AccessTools.Field(dataType, "Members").GetValue(Stubs.Settlement);
members.Add(primarySlot, primaryGroup);
members.Add(secondarySlot, secondaryGroup);
var sites = (IList)AccessTools.Field(dataType, "Sites").GetValue(Stubs.Settlement);
void Site(int group, int factionId)
{
    var site = Activator.CreateInstance(siteType);
    AccessTools.Field(siteType, "Id").SetValue(site, group);
    AccessTools.Field(siteType, "FactionId").SetValue(site, factionId);
    AccessTools.Field(siteType, "Founded").SetValue(site, true);
    sites.Add(site);
}
Site(primaryGroup, primaryId);
Site(secondaryGroup, secondaryId);
AccessTools.Field(bankType, "Separate").SetValue(Stubs.ResearchBank, true);
AccessTools.Field(bankType, "PrimaryFaction").SetValue(Stubs.ResearchBank, primaryId);
AccessTools.Field(bankType, "Primary").SetValue(Stubs.ResearchBank, primaryManager);
var managers = (Dictionary<int, ResearchManager>)AccessTools.Field(bankType, "Colonies").GetValue(Stubs.ResearchBank);
managers.Add(secondaryId, secondaryManager);

MpPlayer Player(int slot, bool spectator, bool connected, int group) => (MpPlayer)Activator.CreateInstance(
    typeof(MpPlayer), BindingFlags.Instance | BindingFlags.NonPublic, null,
    new object[] { slot, "Fixture", 0, false, spectator, connected, group }, null);
Stubs.Players.Add(primarySlot, Player(primarySlot, false, true, primaryGroup));
Stubs.Players.Add(secondarySlot, Player(secondarySlot, false, true, secondaryGroup));

var addAction = AccessTools.DeclaredMethod(typeof(Startup), "ResearchQueueAction");
ResearchProjectDef Project(string name)
{
    var def = new ResearchProjectDef { defName = name };
    DefDatabase<ResearchProjectDef>.Add(def);
    return def;
}
var homeProject = Project("Probe_Home");
var guestProject = Project("Probe_Guest");
var failedProject = Project("Probe_Failed");
void InvokeAction(int operation, ResearchProjectDef def, int? group = null, int? factionId = null) =>
    addAction.Invoke(null, new object[] { operation, def.defName, 0,
        group ?? Stubs.Players.GetValueOrDefault(Stubs.Slot)?.Colony ?? -1,
        factionId ?? Stubs.CurrentFaction.loadID });
void Add(ResearchProjectDef def) => InvokeAction(1, def);
bool RejectFormerAssignment(int group, int factionId)
{
    try
    {
        InvokeAction(1, failedProject, group, factionId);
    }
    catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { return true; }
    return false;
}
bool Rejected()
{
    try { Add(failedProject); }
    catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { return true; }
    return false;
}
List<ResearchProjectDef> Projects(object queue) => (List<ResearchProjectDef>)Stubs.ProjectsField.GetValue(queue);
void Enter(int slot, Faction faction, ResearchManager manager)
{
    Stubs.Slot = slot;
    Stubs.CurrentFaction = faction;
    game.researchManager = manager;
}

Check(store.PrimaryFactionId == -1 && !members.ContainsKey(0), "fixture starts with a missing LFS owner cache and no slot-zero member");
Enter(secondarySlot, secondary, secondaryManager);
AccessTools.Field(bankType, "PrimaryFaction").SetValue(Stubs.ResearchBank, -1);
Check(Rejected() && store.PrimaryFactionId == -1, "an ambiguous owner is never inferred from the guest");
AccessTools.Field(bankType, "PrimaryFaction").SetValue(Stubs.ResearchBank, primaryId);
Add(guestProject);
Add(guestProject);
var secondaryQueue = queueOf.Invoke(null, null);
Check(store.PrimaryFactionId == primaryId, "secondary caller initializes LFS ownership from CT's persisted primary faction");
Check(!ReferenceEquals(secondaryQueue, primaryQueue) && Projects(secondaryQueue).SequenceEqual(new[] { guestProject })
    && Projects(primaryQueue).Count == 0, "secondary Add affects only the secondary research queue");

Enter(primarySlot, primary, primaryManager);
Add(homeProject);
Check(ReferenceEquals(queueOf.Invoke(null, null), primaryQueue) && Projects(primaryQueue).SequenceEqual(new[] { homeProject })
    && Projects(secondaryQueue).SequenceEqual(new[] { guestProject }), "primary and secondary project queues remain independent");

Enter(secondarySlot, secondary, secondaryManager);
var secondProject = Project("Probe_Prerequisite");
var dependent = Project("Probe_Dependent");
dependent.prerequisites = new List<ResearchProjectDef> { secondProject };
Stubs.IsHost = false;
var nativeAdd = AccessTools.DeclaredMethod(lfs.GetType("UIRethemed.Research.QueueActions", true), "Add", new[] { typeof(ResearchProjectDef) });
nativeAdd.Invoke(null, new object[] { dependent });
Check(Stubs.WireVersion == 2 && Stubs.WireArguments.SequenceEqual(new object[] { 1, dependent.defName, 0, secondaryGroup, secondaryId }),
    "guest sends the expected group and faction in the versioned request");
Check(Projects(secondaryQueue).SequenceEqual(new[] { guestProject }), "guest click waits for the host to apply the request");
Stubs.IsHost = true;
Add(dependent);
Check(Projects(secondaryQueue).SequenceEqual(new[] { guestProject, secondProject, dependent }),
    "adding a project queues prerequisites only for the acting guest");
InvokeAction(4, secondProject);
Check(Projects(secondaryQueue).SequenceEqual(new[] { guestProject }) &&
    Projects(primaryQueue).SequenceEqual(new[] { homeProject }), "removing a prerequisite leaves the other colony alone");
var live = (IDictionary)AccessTools.Field(typeof(LfsResearchColonyQueues), "liveQueues").GetValue(store);
live.Clear();
secondaryQueue = queueOf.Invoke(null, null);
Check(Projects(secondaryQueue).SequenceEqual(new[] { guestProject }), "guest queue rebuilds from the captured record");
members[secondarySlot] = primaryGroup;
Stubs.Players[secondarySlot] = Player(secondarySlot, false, true, primaryGroup);
Enter(secondarySlot, primary, primaryManager);
Check(RejectFormerAssignment(secondaryGroup, secondaryId) && Projects(primaryQueue).SequenceEqual(new[] { homeProject }),
    "queued research from before a reassignment cannot modify the new colony");
Check(RejectFormerAssignment(primaryGroup, secondaryId), "the same group cannot reuse a request addressed to a former faction");
Check(RejectFormerAssignment(secondaryGroup, primaryId), "the same faction cannot reuse a request addressed to a former group");
members[secondarySlot] = secondaryGroup;
Stubs.Players[secondarySlot] = Player(secondarySlot, false, true, secondaryGroup);
Enter(secondarySlot, secondary, secondaryManager);
managers.Remove(secondaryId);
Check(Rejected(), "missing guest manager cannot fall through to shared research");
managers.Add(secondaryId, secondaryManager);
AccessTools.Field(siteType, "Retired").SetValue(sites[1], true);
Check(Rejected(), "a retired settlement cannot queue research");
AccessTools.Field(siteType, "Retired").SetValue(sites[1], false);
Enter(secondarySlot, secondary, primaryManager);
Check(Rejected(), "secondary member cannot use the primary research manager");
Enter(secondarySlot, primary, primaryManager);
Check(Rejected(), "secondary membership cannot authorize another faction's scoped queue");
Enter(71, secondary, secondaryManager);
Check(Rejected(), "unauthenticated caller cannot change a queue even with a valid scope");
Stubs.Players[71] = Player(71, false, true, secondaryGroup);
Check(Rejected(), "a connected roster entry without CT settlement membership is refused");
Stubs.Players[secondarySlot] = Player(secondarySlot, false, false, secondaryGroup);
Enter(secondarySlot, secondary, secondaryManager);
Check(Rejected(), "disconnected caller cannot change a queue");
Stubs.Players[secondarySlot] = Player(secondarySlot, true, true, secondaryGroup);
Enter(secondarySlot, secondary, secondaryManager);
Check(Rejected(), "spectator cannot change a colony queue");
Check(Projects(primaryQueue).SequenceEqual(new[] { homeProject })
    && Projects(secondaryQueue).SequenceEqual(new[] { guestProject }), "rejected requests leave both queues untouched");
sites.Clear();
Stubs.Players[secondarySlot] = Player(secondarySlot, false, true, 0);
Enter(secondarySlot, primary, primaryManager);
var coopProject = Project("Probe_Coop");
Add(coopProject);
Check(Projects(primaryQueue).SequenceEqual(new[] { homeProject, coopProject }),
    "cooperative group zero still edits the primary faction queue");
Console.WriteLine($"{passed} LFS research ownership checks passed.");

static Assembly UnityFacade(AssemblyLoadContext context, AssemblyName identity)
{
    var stub = typeof(UnityEngine.Event).Assembly;
    var stubName = stub.GetName();
    var metadata = new MetadataBuilder();
    metadata.AddModule(0, metadata.GetOrAddString(identity.Name + ".dll"),
        metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
    metadata.AddAssembly(metadata.GetOrAddString(identity.Name), identity.Version, default,
        default, default, AssemblyHashAlgorithm.None);
    metadata.AddTypeDefinition(TypeAttributes.NotPublic, default, metadata.GetOrAddString("<Module>"),
        default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
    var reference = metadata.AddAssemblyReference(metadata.GetOrAddString(stubName.Name),
        stubName.Version, default, default, default, default);
    const TypeAttributes forwarder = (TypeAttributes)0x00200000;
    foreach (var type in stub.GetExportedTypes().Where(type => !type.IsNested))
        metadata.AddExportedType(forwarder, metadata.GetOrAddString(type.Namespace ?? ""),
            metadata.GetOrAddString(type.Name), reference, 0);
    var builder = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll),
        new MetadataRootBuilder(metadata), new BlobBuilder());
    var image = new BlobBuilder();
    builder.Serialize(image);
    using var stream = new MemoryStream(image.ToArray());
    return context.LoadFromStream(stream);
}

internal static class Stubs
{
    internal static readonly Dictionary<int, MpPlayer> Players = new();
    internal static FieldInfo ProjectsField;
    internal static object Settlement, ResearchBank;
    internal static int Slot;
    internal static int WireVersion;
    internal static object[] WireArguments;
    internal static bool IsHost = true;
    internal static Faction CurrentFaction;
    internal static FactionManager Factions;

    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool Host(ref bool __result) { __result = IsHost; return false; }
    public static bool Version(ref int __result) { __result = 11; return false; }
    public static bool CurrentPlayer(ref int __result) { __result = Slot; return false; }
    public static bool Player(int __0, ref MpPlayer __result)
    {
        __result = Players.GetValueOrDefault(__0);
        return false;
    }
    public static bool Request(int __1, object[] __2)
    {
        WireVersion = __1;
        WireArguments = __2;
        return false;
    }
    public static bool Installed(ref string __result) { __result = "installed|lfs-queue-probe"; return false; }
    public static bool FactionOf(ref Faction __result) { __result = CurrentFaction; return false; }
    public static bool FactionManagerOf(ref FactionManager __result) { __result = Factions; return false; }
    public static bool Data(ref object __result) { __result = Settlement; return false; }
    public static bool Unfinished(ref bool __result) { __result = false; return false; }
    public static bool Skip() => false;

}
