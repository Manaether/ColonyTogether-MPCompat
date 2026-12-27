using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_LfsSaves;
using RimworldMultiplayer.Api;

static void Check(bool success, string message)
{
    if (!success) throw new Exception(message);
    Console.WriteLine("OK " + message);
}

var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
Assembly.LoadFrom(Path.Combine(ws,"3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
var lfs = Assembly.LoadFrom(Path.Combine(ws,"3853842975/Versions/1.7/Assemblies/UIRethemedSaves.dll"));
Type T(string name)=>lfs.GetType("UIRethemed.Saves."+name,true);
MethodInfo M(string owner,string method)=>AccessTools.Method(T(owner),method);
MethodInfo I(string name)=>AccessTools.Method(typeof(Installer),name);
MethodInfo S(string name)=>AccessTools.Method(typeof(Stubs),name);

var ct = Assembly.LoadFrom(Path.Combine(ws,"3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Check(ct.GetType("ColonyTogether.ServerAutosaves",true)!=null &&
    ct.GetType("ColonyTogether.SlicedAutosavePatch",true)!=null &&
    ct.GetType("ColonyTogether.NativeOrdinarySaveClosure",true)!=null,
    "CT has distinct autosave/serializer paths");
var nativeSavePrefix=M("Patch_GameDataSaveLoader_SaveGame","Prefix");
Check(PatchProcessor.GetOriginalInstructions(nativeSavePrefix).Any(i=>i.Calls(M("SaveFolders","InCurrent")))
    && PatchProcessor.GetOriginalInstructions(nativeSavePrefix).Any(i=>i.Calls(M("SaveNotes","Write"))),
    "real LFS save prefix renames and writes sidecar");
Check(PatchProcessor.GetOriginalInstructions(M("EventSaves","Save")).Any(i=>i.Calls(M("SaveFolders","KeepNewest")))
    && PatchProcessor.GetOriginalInstructions(M("EventSaves","Save")).Any(i=>i.Calls(M("QuickSaves","Save"))),
    "real event save rotates files before saving");
Check(PatchProcessor.GetOriginalInstructions(M("QuickSaves","Quickload")).Any(i=>
    i.operand is MethodInfo m && m.Name=="CheckVersionAndLoadGame"),"real quickload bypasses CT");
Check(PatchProcessor.GetOriginalInstructions(M("SaveAndQuit","FromMenu")).Any(i=>i.Calls(M("SaveBackups","Keep"))),
    "real save-and-quit writes local backup before save");

var h=new Harmony("isolated.lfs.saves.probe");
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),prefix:new HarmonyMethod(S("Session")));
h.Patch(I("ReportBlocked"),prefix:new HarmonyMethod(S("Notice")));

// Bind installed LFS prefix functions to harmless stand-in native entry points. Never
// call GameDataSaveLoader, PathForSavedGame, any real save directory or CT transport.
const string lfsOwner = "LazyFridayStudio.UIRethemed.Saves";
var owner = new Harmony(lfsOwner);
(string patch,string mock)[] bindings={
    ("Patch_GameDataSaveLoader_SaveGame","SaveGame"),
    ("Patch_Autosaver_AutosaverTick","Tick"),
    ("Patch_Autosaver_NewAutosaveFileName","AutoName"),
    ("Patch_GenFilePaths_AllSavedGameFiles","Files"),
    ("Patch_GameDataSaveLoader_LoadGame","LoadGame"),
    ("Patch_Dialog_SaveFileList_Save_DoFileInteraction","DialogSave")
};
MethodInfo Native(string name) => AccessTools.Method(typeof(NativeMock), name);
var beforeOwner = new Harmony("probe.before");
var afterOwner = new Harmony("probe.after");
var aliasOwner = new Harmony("probe.saved-method-alias");
beforeOwner.Patch(Native("SaveGame"), prefix: new HarmonyMethod(S("Before")) { before = new[] { lfsOwner } });
foreach (var pair in bindings)
{
    var prefix = new HarmonyMethod(M(pair.patch, "Prefix"));
    if (pair.mock == "SaveGame")
    {
        prefix.priority = Priority.High;
        prefix.after = new[] { beforeOwner.Id };
        prefix.before = new[] { afterOwner.Id };
    }
    owner.Patch(Native(pair.mock), prefix: prefix);
}
afterOwner.Patch(Native("SaveGame"), prefix: new HarmonyMethod(S("After")) { priority = Priority.First, after = new[] { lfsOwner } });
owner.Patch(Native("SaveGame"), prefix: new HarmonyMethod(S("Sibling")));
aliasOwner.Patch(Native("SaveGame"), prefix: new HarmonyMethod(nativeSavePrefix),
    postfix: new HarmonyMethod(nativeSavePrefix));

string PrefixMetadata(Patch patch) => string.Join("|", patch.owner, patch.index, patch.priority,
    patch.debug, patch.uncheckedReferenceBinding, string.Join(",", patch.before), string.Join(",", patch.after));
string[] Snapshot() => Harmony.GetAllPatchedMethods()
    .OrderBy(method => method.DeclaringType!.FullName + "." + method)
    .SelectMany(method =>
    {
        var info = Harmony.GetPatchInfo(method);
        return new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers,
            info.InnerPrefixes, info.InnerPostfixes, info.InnerFinalizers }
            .SelectMany((list, role) => list.Select(p =>
                $"{method.DeclaringType}.{method}|{role}|{PrefixMetadata(p)}|{p.PatchMethod.DeclaringType}.{p.PatchMethod}"));
    }).ToArray();

var settings=RuntimeHelpers.GetUninitializedObject(T("UIRethemedSavesSettings"));
AccessTools.Field(T("UIRethemedSavesMod"),"Settings").SetValue(null,settings);
AccessTools.Field(settings.GetType(),"noAutosaves").SetValue(settings,true);
AccessTools.Field(settings.GetType(),"folder").SetValue(settings,"ProbeFolder");
h.Patch(M("SaveFolders","InCurrent"),prefix:new HarmonyMethod(S("Name")));
h.Patch(M("SaveNotes","Write"),prefix:new HarmonyMethod(S("Sidecar")));
h.Patch(M("SavePictures","Want"),prefix:new HarmonyMethod(S("Sidecar")));
h.Patch(M("ColonistPictures","Take"),prefix:new HarmonyMethod(S("Sidecar")));
h.Patch(M("SaveFolders","FilesIn"),prefix:new HarmonyMethod(S("Files")));
var compat = new Harmony("mpcompat.lfs.saves");
var nativeBefore = bindings.ToDictionary(pair => pair.mock,
    pair => Harmony.GetPatchInfo(Native(pair.mock)).Prefixes.ToArray());
var baseline = Snapshot();

// Multiple registrations of the exact LFS owner/method must fail before touching guards
// or removing an alias. Register the duplicate on a second harmless native mock.
owner.Patch(Native("DuplicateTick"), prefix: new HarmonyMethod(M("Patch_Autosaver_AutosaverTick", "Prefix")));
var ambiguous = Snapshot();
try
{
    Installer.Install(lfs, compat);
    throw new Exception("Ambiguous native binding unexpectedly installed");
}
catch (InvalidOperationException failure) when (failure.Message.Contains("expected one installed LFS prefix, found 2"))
{
    Check(ambiguous.SequenceEqual(Snapshot()), "duplicate native binding rejected without mutation");
}
owner.Unpatch(Native("DuplicateTick"), HarmonyPatchType.Prefix, lfsOwner);
Check(baseline.SequenceEqual(Snapshot()), "test duplicate removed without altering original sites");

foreach (var failAfter in new[] { 7, 23, 26 })
{
    var injected = new InvalidOperationException("Injected installation failure");
    try
    {
        Installer.Install(lfs, compat, count =>
        {
            if (count == failAfter)
                throw injected;
        });
        throw new Exception("Injected failure did not run");
    }
    catch (InvalidOperationException failure) when (ReferenceEquals(failure, injected))
    {
        Check(baseline.SequenceEqual(Snapshot()), $"full Harmony metadata restored after mutation {failAfter}");
        NativeMock.Tick();
        Check(NativeMock.Ticks == 0, "original solo autosave prefix still detours the native method");
    }
}

var count = Installer.Install(lfs, compat);
Check(count == 26, "all exact save guards installed on retry");
foreach (var pair in bindings)
{
    var info = Harmony.GetPatchInfo(Native(pair.mock));
    var oldPrefixes = nativeBefore[pair.mock];
    var source = M(pair.patch, "Prefix");
    Check(info.Prefixes.Count == oldPrefixes.Length &&
        info.Prefixes.Zip(oldPrefixes).All(slots => PrefixMetadata(slots.First) == PrefixMetadata(slots.Second) &&
            (slots.Second.owner == lfsOwner && slots.Second.PatchMethod == source
                ? slots.First.PatchMethod.DeclaringType == typeof(Installer)
                : slots.First.PatchMethod == slots.Second.PatchMethod)),
        "only exact registered prefix changed for " + pair.mock);
}
Check(Harmony.GetPatchInfo(Native("SaveGame")).Postfixes.Single(p => p.owner == aliasOwner.Id)
    .PatchMethod == nativeSavePrefix, "same-method postfix remains intact");
aliasOwner.Unpatch(Native("SaveGame"), HarmonyPatchType.All, aliasOwner.Id);

void Invoke(string owner,string method,params object[] args)=>M(owner,method).Invoke(null,args);

Stubs.InSession=true;
Check(NativeMock.SaveGame("Server save fixture")=="Server save fixture" && Stubs.Sidecars==0 && Stubs.Names==0,
    "MP save path untouched; no LFS sidecars");
NativeMock.Tick();
Check(NativeMock.Ticks==1,"MP does not suppress CT autosaver tick");
Check(NativeMock.AutoName()=="native-auto" && NativeMock.Files().Single().Name=="native.rws",
    "MP native autosave names and file lists untouched");
NativeMock.LoadGame(""); NativeMock.DialogSave("probe");
Check(Stubs.Names==0,"MP native manual save skips LFS backup/name side effects");
Invoke("QuickSaves","Quicksave");
Invoke("QuickSaves","Quickload");
Invoke("QuickSaves","Save","probe");
Invoke("SaveAndQuit","FromMenu",false);
Check(Stubs.Rejections==4,"MP actual LFS quicksave/quickload/save and quit explicitly refused");
Check(!(bool)M("SaveAndQuit","get_InMenu").Invoke(null,null) &&
    !(bool)M("SaveWindow","Themed").Invoke(null,new object[]{null}),"MP uses native UI");
Check(M("SaveAndQuit","OwnSaveHere").Invoke(null,null)==null && (string)M("SaveFolders","Unused").Invoke(null,new object[]{"server-default"})=="server-default","MP native save dialog suggestion not replaced with LFS folder state");
Invoke("EventSaves","LetterCame",(object)null!);
Invoke("SaveFolders","KeepNewest","BadEvent",0);
Check(!(bool)M("SaveFolders","DeleteSave").Invoke(null,new object[]{"never-real-save-mpcompat-probe"})
    && !(bool)M("SaveFolders","Rename").Invoke(null,new object[]{"X","Y"})
    && !(bool)M("SaveFolders","Delete").Invoke(null,new object[]{"X"})
    && !(bool)M("SaveFolders","RenameSave").Invoke(null,new object[]{"X","Y"})
    && !(bool)M("SaveFolders","CopySave").Invoke(null,new object[]{"X","Y"})
    && M("SaveFolders","MoveSave").Invoke(null,new object[]{"X","Y"})==null,
    "MP actual LFS direct file mutations refuse");
Check(Stubs.Rejections==10,"file management rejection feedback");
var keys=0; var resets=0;
AccessTools.Field(typeof(Installer),"checkKeys").SetValue(null,(Action)(()=>keys++));
AccessTools.Field(typeof(Installer),"forgetLoading").SetValue(null,(Action)(()=>resets++));
Invoke("SavesUpdate","Update");
Check(keys==1 && resets==1,"MP frame discards pending load and only handles safe hotkeys");

Stubs.InSession=false;
Stubs.Trace.Clear();
Check(NativeMock.SaveGame("fixture")=="ProbeFolder-fixture" && Stubs.Sidecars==3 && Stubs.Names==1,
    "SP still runs real LFS folder and sidecar prefix (all I/O mocked)");
Check(Stubs.Trace.SequenceEqual(new[] { "before", "lfs", "after" }), "SP retains native prefix ordering constraints");
NativeMock.Tick();
Check(NativeMock.Ticks==1,"SP no-autosave setting still respected");
Check(NativeMock.Files().Single().Name=="lfs.rws","SP still runs real LFS save list prefix (I/O mocked)");
Check((bool)I("Quiet").Invoke(null,null) && (bool)I("Reject").Invoke(null,null),
    "SP no guard blocks normal LFS behavior");
Stubs.InSession=true;
Check(NativeMock.SaveGame("Second server save")=="Second server save" && Stubs.Sidecars==3,
    "new MP session returns to native save handling");

public static class NativeMock
{
    public static int Ticks;
    [MethodImpl(MethodImplOptions.NoInlining)] public static string SaveGame(string fileName)=>fileName;
    [MethodImpl(MethodImplOptions.NoInlining)] public static void Tick()=>Ticks++;
    [MethodImpl(MethodImplOptions.NoInlining)] public static void DuplicateTick() { }
    [MethodImpl(MethodImplOptions.NoInlining)] public static string AutoName()=>"native-auto";
    [MethodImpl(MethodImplOptions.NoInlining)] public static IEnumerable<FileInfo> Files()=>new[]{new FileInfo("native.rws")};
    [MethodImpl(MethodImplOptions.NoInlining)] public static void LoadGame(string saveFileName){}
    [MethodImpl(MethodImplOptions.NoInlining)] public static void DialogSave(string name){}
}
public static class Stubs
{
    public static bool InSession;
    public static int Rejections, Sidecars, Names;
    public static readonly List<string> Trace = new();
    public static void Before() => Trace.Add("before");
    public static void After() => Trace.Add("after");
    public static void Sibling() { }
    public static bool Session(ref bool __result){__result=InSession;return false;}
    public static bool Notice(){Rejections++;return false;}
    public static bool Sidecar(){Sidecars++;return false;}
    public static bool Name(string name,ref string __result){Trace.Add("lfs");Names++;__result="ProbeFolder-"+name;return false;}
    public static bool Files(ref List<FileInfo> __result){__result=new(){new("lfs.rws")};return false;}
}
