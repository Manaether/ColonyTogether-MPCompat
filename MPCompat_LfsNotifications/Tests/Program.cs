using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_LfsNotifications;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx, n) =>
    File.Exists(Path.Combine(game,n.Name+".dll")) ? ctx.LoadFromAssemblyPath(Path.Combine(game,n.Name+".dll")) : null;
var ct = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"));
Assembly.LoadFrom(Path.Combine(ws, "3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
Assembly.LoadFrom(Path.Combine(ws, "3827650605/Versions/1.7/Assemblies/UIRethemedNotifications.dll"));
int total = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    total++;
}

var sandbox = new Harmony("isolated.questletter.probe");
void Stub(MethodBase method, string handler) => sandbox.Patch(method, prefix: new HarmonyMethod(typeof(ProbeSession), handler));
foreach (var name in new[] { "Message", "Warning", "Error" })
    Stub(AccessTools.Method(typeof(Log), name, new[] { typeof(string) }), nameof(ProbeSession.Record));
Stub(AccessTools.PropertyGetter(typeof(GenFilePaths), "SaveDataFolderPath"), nameof(ProbeSession.Scratch));
Stub(AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose"), nameof(ProbeSession.Off));
var pack = (ModContentPack)RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
foreach (var field in new[] { "packageIdInt", "packageIdPlayerFacingInt" })
    AccessTools.Field(typeof(ModContentPack), field).SetValue(pack, "mpcompat.lfs.notifications");
var packs = (IDictionary)AccessTools.Field(ct.GetType("ColonyTogether.GenericModWatch", true), "packOf").GetValue(null);
packs[typeof(Startup).Assembly] = pack;
var watcher = ct.GetType("ColonyTogether.AnsweredLetterWindows", true);
var check = AccessTools.DeclaredMethod(watcher, "Check");
var listed = AccessTools.DeclaredMethod(watcher, "Listed");
Check(PatchProcessor.GetOriginalInstructions(check).Count(i => i.Calls(listed)) == 1,
    "CT 0.64 decides whether to close a choice from a single client-list lookup");
RuntimeHelpers.RunClassConstructor(typeof(Startup).TypeHandle);
Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(LetterStack), nameof(LetterStack.LettersOnGUI)))?.Owners
    .Contains("mpcompat.lfs.notifications") == true, "startup keeps LFS notification filtering installed");
Check(PatchProcessor.GetCurrentInstructions(check).Count(i =>
    i.Calls(AccessTools.DeclaredMethod(typeof(QuestLetters), "StillListed"))) == 1 &&
    Harmony.GetPatchInfo(AccessTools.DeclaredMethod(watcher, "Opened")).Owners.Contains("mpcompat.lfs.notifications"),
    "only window monitoring is changed, leaving CT's initial membership check intact");
Check(!QuestLetters.Available(42, 17), "offline status cannot authorize a choice");
var quest = (Quest)RuntimeHelpers.GetUninitializedObject(typeof(Quest));
quest.id = 17;
var join = (ChoiceLetter_AcceptVisitors)RuntimeHelpers.GetUninitializedObject(typeof(ChoiceLetter_AcceptVisitors));
join.ID = 42;
join.disappearAtTick = -1;
join.quest = quest;
var stack = new List<Letter> { join };
Stub(AccessTools.PropertyGetter(typeof(ChoiceLetter_AcceptVisitors), nameof(Letter.CanShowInLetterStack)), nameof(ProbeSession.CanShow));
Check(QuestLetters.Matches(stack, 42, 17, _ => true), "an active visitor offer can be verified");
ProbeSession.VisitorAvailable = false;
Check(!QuestLetters.Matches(stack, 42, 17, _ => true), "a departed visitor cannot keep a stale choice open");
ProbeSession.VisitorAvailable = true;
Stub(AccessTools.PropertyGetter(typeof(Find), nameof(Find.TickManager)), nameof(ProbeSession.Clock));
join.disappearAtTick = 0;
Check(!QuestLetters.Matches(stack, 42, 17, _ => true), "a real timeout still expires the offer");
join.disappearAtTick = -1;
var ordinary = (NewQuestLetter)RuntimeHelpers.GetUninitializedObject(typeof(NewQuestLetter));
ordinary.ID = 42;
ordinary.quest = quest;
ordinary.disappearAtTick = -1;
Check(!QuestLetters.Matches(new[] { ordinary }, 42, 17, _ => true), "a normal quest notice stays outside the fix");
Check(!QuestLetters.Matches(stack, 42, 17, _ => false), "a different colony or a dismissed letter is refused");
Check(!QuestLetters.Matches(stack, 42, 18, _ => true) && !QuestLetters.Matches(stack, 41, 17, _ => true),
    "wrong quest or letter is refused");
stack.Add(join);
Check(!QuestLetters.Matches(stack, 42, 17, _ => true), "ambiguous letter IDs are refused");
stack.Clear();
Check(!QuestLetters.Matches(stack, 42, 17, _ => true), "a truly removed letter stays closed");
var choice = new QuestLetters.CheckState();
int requests = 0;
Action<bool?> reply = null;
void Verify(Action<bool?> callback) { requests++; reply = callback; }

Check(choice.Keep(1, Verify) && choice.Keep(2.2, Verify) && requests == 1,
    "a gap longer than CT's one-second cutoff can wait for one host reply");
reply(true);
Check(choice.Keep(2.5, Verify) && requests == 1, "an unanswered host choice survives a missing guest copy");
Check(choice.Keep(8, Verify) && requests == 2, "a missing guest copy is rechecked after a bounded interval");
reply(false);
Check(!choice.Keep(8.1, Verify) && !choice.Keep(9.5, Verify) && requests == 2,
    "a host removal restores CT closure without a retry loop");
choice.Reset();
choice.Keep(11, Verify);
var oldReply = reply;
choice.Reset();
choice.Keep(12, Verify);
oldReply(false);
Check(choice.Keep(12.1, Verify) && requests == 4, "a late reply cannot close a new gap");
Check(choice.Keep(23, Verify) && requests == 4, "a slow host does not receive duplicate requests");
Check(!choice.Keep(43, Verify), "an unanswered check times out");
reply(true);
Check(!choice.Keep(44, Verify), "a timed out reply cannot revive a choice");
choice.Reset();
Check(choice.Keep(46, _ => throw new InvalidOperationException()) && choice.Keep(47, Verify) && requests == 4,
    "one failed transport waits before retrying");
Check(choice.Keep(51, Verify) && requests == 5, "a transient failure gets a single retry");
reply(null);
Check(!choice.Keep(52, Verify) && requests == 5, "repeated transport errors restore normal closure");

// Isolate the two letter stacks and the network boundary, keeping the real
// CT lookup, mod request arguments, verification and callback path.
Stub(AccessTools.PropertyGetter(typeof(Find), nameof(Find.LetterStack)), nameof(ProbeSession.Stack));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.InSession)), nameof(ProbeSession.On));
Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.IsHost)), nameof(ProbeSession.IsHost));
foreach (string field in new[] { nameof(Multiplayer.CurrentPlayer), nameof(Multiplayer.LocalPlayer) })
    Stub(AccessTools.PropertyGetter(typeof(Multiplayer), field), nameof(ProbeSession.Slot));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.Player)), nameof(ProbeSession.Player));
Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RequestAction)), nameof(ProbeSession.Request));
var data = AccessTools.PropertyGetter(ct.GetType("ColonyTogether.OwnershipContext", true), "Data");
sandbox.Patch(data, prefix: new HarmonyMethod(AccessTools.Method(typeof(ProbeSession), nameof(ProbeSession.Roster))
    .MakeGenericMethod(data.ReturnType)));
Stub(AccessTools.DeclaredMethod(ct.GetType("ColonyTogether.AllyAlerts", true), "InStackFor"), nameof(ProbeSession.Visible));
var open = AccessTools.DeclaredMethod(typeof(QuestLetters), "Opened").CreateDelegate<Action<Window, Letter>>();
var keep = AccessTools.DeclaredMethod(typeof(QuestLetters), "StillListed").CreateDelegate<Func<int, Window, bool>>();
var dialog = (Dialog_NodeTree)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_NodeTree));
ProbeSession.GuestStack.LettersListForReading.Add(join);
ProbeSession.HostStack.LettersListForReading.Add(join);
open(dialog, join);
Check(keep(42, dialog) && ProbeSession.Count == 0, "an open listed guest dialog needs no query");
ProbeSession.Colony = 3;
Check(!keep(42, dialog), "a listed choice cannot follow a controller to a different colony in the same slot");
ProbeSession.Colony = 2;
Check(!keep(42, dialog), "switching back during the native close delay cannot revive a stale choice");
open(dialog, join);
ProbeSession.Spectator = true;
Check(!keep(42, dialog), "spectator transition closes a stale choice even when the local copy remains");
ProbeSession.Spectator = false;
open(dialog, join);
Check(keep(42, dialog) && ProbeSession.Count == 0, "an authorized fresh opening restores the choice without polling");
ProbeSession.GuestStack.LettersListForReading.Clear();
Check(keep(42, dialog) && ProbeSession.Count == 1 && ProbeSession.CheckedSender == 7,
    "guest loss sends exact letter and quest IDs and checks the actual sender on the host");
var unrelated = (Dialog_NodeTree)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_NodeTree));
Check(!keep(42, unrelated) && ProbeSession.Count == 1, "another window cannot borrow the confirmation");
ProbeSession.Host = true;
ProbeSession.Spectator = true;
Check(!QuestLetters.Available(42, 17), "a spectator cannot query a colony choice");
ProbeSession.Spectator = false;
quest.id = 0;
Check(QuestLetters.Available(42, 0), "the first quest can have ID zero");
quest.id = 17;
ProbeSession.HostStack.LettersListForReading.Clear();
Check(!QuestLetters.Available(42, 17) && !keep(42, dialog), "a real host removal wins on the host");
ProbeSession.Host = false;
open(dialog, join);
Check(!keep(42, dialog) && ProbeSession.Count == 2, "a real host removal reaches the guest");
Console.WriteLine($"{total} quest notification checks passed.");

internal static class ProbeSession
{
    public static bool Host, Spectator, VisitorAvailable = true;
    public static int Count, CheckedSender;
    public static int Colony = 2;
    public static readonly LetterStack HostStack = new(), GuestStack = new();
    public static bool CanShow(ref bool __result) { __result = VisitorAvailable; return false; }
    public static bool Clock(ref TickManager __result)
    {
        __result = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
        return false;
    }
    public static bool Stack(ref LetterStack __result) { __result = Host ? HostStack : GuestStack; return false; }
    public static bool On(ref bool __result) { __result = true; return false; }
    public static bool IsHost(ref bool __result) { __result = Host; return false; }
    public static bool Slot(ref int __result) { __result = 7; return false; }
    public static bool Player(int __0, ref MpPlayer __result)
    {
        __result = (MpPlayer)Activator.CreateInstance(typeof(MpPlayer), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { __0, "Guest", 0, false, Spectator, true, Colony }, null);
        return false;
    }
    public static bool Roster<T>(ref T __result) { __result = (T)RuntimeHelpers.GetUninitializedObject(typeof(T)); return false; }
    public static bool Visible(int __1, ref bool __result) { CheckedSender = __1; __result = __1 == 7; return false; }
    public static bool Request(object[] __2, Action<ActionStatus, object, string> __3)
    {
        Count++;
        __3(ActionStatus.Pending, null, null);
        bool result;
        Host = true;
        try { result = QuestLetters.Available((int)__2[0], (int)__2[1]); }
        finally { Host = false; }
        __3(ActionStatus.Completed, result, null);
        return false;
    }
    private static string scratch;
    public static bool Scratch(ref string __result) { __result = scratch ??= Directory.CreateTempSubdirectory("letter-probe-").FullName; return false; }
    public static bool Record(string __0) { Console.WriteLine(__0); return false; }
    public static bool Off(ref bool __result) { __result = false; return false; }
}
