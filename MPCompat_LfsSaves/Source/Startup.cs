using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_LfsSaves
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        static Startup()
        {
            if (!Multiplayer.Available) return;
            var target = AccessTools.TypeByName("UIRethemed.Saves.UIRethemedSavesMod")?.Assembly;
            if (target == null) return;
            try
            {
                var count = Installer.Install(target, new Harmony("mpcompat.lfs.saves"));
                Log.Message($"[MPCompat_LfsSaves] Guarded {count} LFS save entry points; CT manages saves in multiplayer.");
            }
            catch (Exception ex)
            {
                Log.Error("[MPCompat_LfsSaves] Could not install the LFS save guard: " + ex);
            }
        }
    }

    /// <summary>
    /// Only LFS-specific save behavior is replaced. Never patch CT's save routines,
    /// its ownership checks, a vanilla save loader, or a filesystem API.
    /// </summary>
    public static class Installer
    {
        private const string LfsOwner = "LazyFridayStudio.UIRethemed.Saves";
        private const string LfsNs = "UIRethemed.Saves.";
        private delegate void RefSaveName(ref string fileName);
        private delegate bool RefAutoName(ref string result);
        private delegate bool RefSaveFiles(ref IEnumerable<FileInfo> result);

        private static RefSaveName originalSaveName;
        private static Func<bool> originalAutosaverTick;
        private static RefAutoName originalAutosaveName;
        private static RefSaveFiles originalSavedFiles;
        private static Action<string> originalLoadGame;
        private static Action<string> originalDialogSave;
        private static Action checkKeys, forgetLoading;

        public static bool UseLfs => !Multiplayer.InSession;

        public static int Install(Assembly target, Harmony harmony) => Install(target, harmony, null);

        internal static int Install(Assembly target, Harmony harmony, Action<int> afterMutation)
        {
            // Harmony's public Unpatch overloads match methods across owners and patch types,
            // or remove an owner's whole patch type. Use the same state and wrapper builder
            // as Harmony 3's PatchProcessor so we can replace one prefix slot precisely.
            var assembly = typeof(Harmony).Assembly;
            var state = assembly.GetType("HarmonyLib.HarmonySharedState", true);
            var functions = assembly.GetType("HarmonyLib.PatchFunctions", true);
            var locker = AccessTools.PropertyGetter(typeof(PatchProcessor), "locker")
                .CreateDelegate<Func<object>>();
            var read = AccessTools.Method(state, "GetPatchInfo", new[] { typeof(MethodBase) })
                .CreateDelegate<Func<MethodBase, PatchInfo>>();
            var update = AccessTools.Method(functions, "UpdateWrapper", new[] { typeof(MethodBase), typeof(PatchInfo) })
                .CreateDelegate<Func<MethodBase, PatchInfo, MethodInfo>>();

            lock (locker())
            {
                return InstallLocked(target, harmony, read, update, afterMutation);
            }
        }

        private static int InstallLocked(Assembly target, Harmony harmony, Func<MethodBase, PatchInfo> read,
            Func<MethodBase, PatchInfo, MethodInfo> update, Action<int> afterMutation)
        {
            // Validate every bound signature and exact LFS owner before any detours change.
            var nativeEdits = new List<(MethodBase method, Patch source, MethodInfo wrapper)>();
            var nativePatched = Harmony.GetAllPatchedMethods()
                .Select(method => (method, prefixes: read(method)?.prefixes ?? Array.Empty<Patch>())).ToArray();
            void BindNative<T>(string type, string wrapper, Action<T> assign) where T : Delegate
            {
                var lfsMethod = Exact(target, type, "Prefix");
                var rewritten = AccessTools.Method(typeof(Installer), wrapper);
                var originals = nativePatched.SelectMany(site => site.prefixes
                    .Where(p => p.owner == LfsOwner && p.PatchMethod == lfsMethod)
                    .Select(p => (source: p, native: site.method))).ToArray();
                if (originals.Length != 1)
                    throw new InvalidOperationException($"{type}: expected one installed LFS prefix, found {originals.Length}.");
                assign((T)lfsMethod.CreateDelegate(typeof(T)));
                nativeEdits.Add((originals[0].native, originals[0].source, rewritten));
            }
            BindNative<RefSaveName>("Patch_GameDataSaveLoader_SaveGame", nameof(SaveName), d => originalSaveName = d);
            BindNative<Func<bool>>("Patch_Autosaver_AutosaverTick", nameof(AutosaverTick), d => originalAutosaverTick = d);
            BindNative<RefAutoName>("Patch_Autosaver_NewAutosaveFileName", nameof(AutosaveName), d => originalAutosaveName = d);
            BindNative<RefSaveFiles>("Patch_GenFilePaths_AllSavedGameFiles", nameof(SavedFiles), d => originalSavedFiles = d);
            BindNative<Action<string>>("Patch_GameDataSaveLoader_LoadGame", nameof(LoadGame), d => originalLoadGame = d);
            BindNative<Action<string>>("Patch_Dialog_SaveFileList_Save_DoFileInteraction", nameof(DialogSave), d => originalDialogSave = d);

            var guards = new List<(MethodInfo target, MethodInfo guard)>();
            void BindGuard(string type, string method, string prefix, Type returnType)
            {
                var original = Exact(target, type, method);
                if (original.ReturnType != returnType || !original.IsStatic)
                    throw new InvalidOperationException($"Unexpected signature for {type}.{method}");
                guards.Add((original, AccessTools.Method(typeof(Installer), prefix)));
            }

            BindGuard("EventSaves", "LetterCame", nameof(Quiet), typeof(void));
            BindGuard("EventSaves", "Save", nameof(Quiet), typeof(void));
            BindGuard("QuickSaves", "Quicksave", nameof(Reject), typeof(void));
            BindGuard("QuickSaves", "Quickload", nameof(Reject), typeof(void));
            BindGuard("QuickSaves", "Save", nameof(Reject), typeof(void));
            BindGuard("SaveAndQuit", "FromMenu", nameof(Reject), typeof(void));
            BindGuard("SaveAndQuit", "get_InMenu", nameof(ReturnFalse), typeof(bool));
            BindGuard("SaveAndQuit", "OwnSaveHere", nameof(ReturnNull), typeof(string));
            BindGuard("SaveFolders", "Unused", nameof(UnchangedName), typeof(string));
            BindGuard("SaveWindow", "Themed", nameof(ReturnFalse), typeof(bool));
            BindGuard("SavesUpdate", "Update", nameof(LfsUpdate), typeof(void));
            BindGuard("SaveFolders", "KeepNewest", nameof(Quiet), typeof(void));
            BindGuard("SaveFolders", "Rename", nameof(RejectBool), typeof(bool));
            BindGuard("SaveFolders", "Delete", nameof(RejectBool), typeof(bool));
            BindGuard("SaveFolders", "DeleteSave", nameof(RejectBool), typeof(bool));
            BindGuard("SaveFolders", "RenameSave", nameof(RejectBool), typeof(bool));
            BindGuard("SaveFolders", "CopySave", nameof(RejectBool), typeof(bool));
            BindGuard("SaveFolders", "MoveSave", nameof(RejectString), typeof(string));
            BindGuard("SaveBackups", "Keep", nameof(Quiet), typeof(void));
            BindGuard("SaveBackups", "Restore", nameof(RejectString), typeof(string));

            checkKeys = Exact(target, "QuickSaves", "CheckKeys").CreateDelegate<Action>();
            forgetLoading = Exact(target, "SavesUpdate", "StartedNewGame").CreateDelegate<Action>();

            var undo = new Stack<(MethodBase method, Patch[] prefixes)>();
            void Change(MethodBase method, Action<PatchInfo> apply)
            {
                var info = read(method) ?? new PatchInfo();
                // Record before detouring. Harmony can fail after modifying the method body.
                undo.Push((method, info.prefixes));
                apply(info);
                afterMutation?.Invoke(undo.Count);
            }

            try
            {
                foreach (var guard in guards)
                    Change(guard.target, _ => harmony.Patch(guard.target, prefix:
                        new HarmonyMethod(guard.guard) { priority = Priority.First }));

                foreach (var edit in nativeEdits)
                {
                    Change(edit.method, info =>
                    {
                        // Retain the owner so other mods' before/after references still apply.
                        // Match by owner and method, never by Patch.Equals (which matches aliases).
                        var prefixes = (Patch[])info.prefixes.Clone();
                        var slot = Array.FindIndex(prefixes, p => p.owner == LfsOwner &&
                            p.PatchMethod == edit.source.PatchMethod);
                        if (slot < 0)
                            throw new InvalidOperationException($"LFS prefix disappeared from {edit.method}.");
                        var source = prefixes[slot];
                        prefixes[slot] = new Patch(new HarmonyMethod(edit.wrapper)
                        {
                            priority = source.priority,
                            before = source.before,
                            after = source.after,
                            debug = source.debug,
                            uncheckedReferenceBinding = source.uncheckedReferenceBinding
                        }, source.index, source.owner);
                        info.prefixes = prefixes;
                        update(edit.method, info);
                    });
                }

                return undo.Count;
            }
            catch (Exception installationError)
            {
                var rollbackErrors = new List<Exception>();
                while (undo.TryPop(out var previous))
                {
                    try
                    {
                        var info = read(previous.method) ?? new PatchInfo();
                        info.prefixes = previous.prefixes;
                        update(previous.method, info);
                    }
                    catch (Exception restoreError)
                    {
                        rollbackErrors.Add(new InvalidOperationException(
                            $"Could not restore Harmony prefixes for {previous.method}.", restoreError));
                    }
                }

                if (rollbackErrors.Count != 0)
                    throw new AggregateException("LFS save guard installation and rollback failed.",
                        new[] { installationError }.Concat(rollbackErrors));
                throw;
            }
        }
        private static MethodInfo Exact(Assembly target, string type, string method)
        {
            var owner = target.GetType(LfsNs + type, true);
            var matches = owner.GetMethods(AccessTools.all).Where(m => m.DeclaringType == owner && m.Name == method).ToArray();
            return matches.Length == 1 ? matches[0] : throw new MissingMethodException(owner.FullName, method);
        }

        private static void SaveName(ref string fileName)
        {
            if (UseLfs) originalSaveName(ref fileName);
        }
        private static bool AutosaverTick() => !UseLfs || originalAutosaverTick();
        private static bool AutosaveName(ref string __result) => !UseLfs || originalAutosaveName(ref __result);
        private static bool SavedFiles(ref IEnumerable<FileInfo> __result) => !UseLfs || originalSavedFiles(ref __result);
        private static void LoadGame(string saveFileName)
        {
            if (UseLfs) originalLoadGame(saveFileName);
        }
        private static void DialogSave(string __0)
        {
            if (UseLfs) originalDialogSave(__0);
        }

        private static bool Quiet() => UseLfs;
        private static bool ReturnFalse(ref bool __result)
        {
            if (UseLfs) return true;
            __result = false;
            return false;
        }
        private static bool ReturnNull(ref string __result)
        {
            if (UseLfs) return true;
            __result = null;
            return false;
        }
        private static bool UnchangedName(string name, ref string __result)
        {
            if (UseLfs) return true;
            __result = name;
            return false;
        }
        private static bool Reject()
        {
            if (UseLfs) return true;
            ReportBlocked();
            return false;
        }
        private static bool RejectBool(ref bool __result)
        {
            if (UseLfs) return true;
            __result = false;
            ReportBlocked();
            return false;
        }
        private static bool RejectString(ref string __result)
        {
            if (UseLfs) return true;
            __result = null;
            ReportBlocked();
            return false;
        }
        private static void ReportBlocked()
        {
            Messages.Message("Use ColonyTogether's multiplayer save and exit controls in this session.", MessageTypeDefOf.RejectInput, false);
        }
        private static bool LfsUpdate()
        {
            if (UseLfs) return true;
            // Do not write sidecars or tidy pictures from the replicated copy.
            // Clear LFS's pending 'loadedFrom' filename before returning to SP.
            forgetLoading();
            checkKeys(); // Preserve a rejection message for the configured hotkeys.
            return false;
        }
    }
}
