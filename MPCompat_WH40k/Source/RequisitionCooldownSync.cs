using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WH40k
{
    internal static class RequisitionCooldownSync
    {
        private const string HarmonyId = "mpcompat.wh40k.requisitioncooldowns";
        private static MethodInfo rulesGetter, activeGetter;
        private static Func<int> worldNow;
        private static Func<bool> independentClocks;
        private static FieldInfo clocksSynced;
        private static Func<Map, object> clockOf;
        private static Func<Map, int> mapTick;
        private static Func<Dictionary<string, int>> nativeDictionary;
        private static MethodInfo catalogsGetter, entryKey;
        private static FieldInfo catalogEntries, entryThing, cooldownDays;
        private static readonly MethodInfo nativeRead = AccessTools.Method(typeof(Dictionary<string, int>), "TryGetValue",
            new[] { typeof(string), typeof(int).MakeByRefType() });
        private static readonly MethodInfo nativeWrite = AccessTools.PropertySetter(typeof(Dictionary<string, int>), "Item");
        private static readonly MethodInfo nativeTicks = AccessTools.PropertyGetter(typeof(TickManager), "TicksGame");
        private static bool installed;
        internal static bool Installed => installed;

        internal static bool Install()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11 ||
                !Multiplayer.Supports(nameof(Multiplayer.ThingColony)) ||
                !Multiplayer.Supports(nameof(Multiplayer.SendNow)) ||
                !Multiplayer.Supports(nameof(Multiplayer.RegisterHostField)))
                return false;
            var harmony = new Harmony(HarmonyId);
            try
            {
                var util = AccessTools.TypeByName("MIM40kFactions.Logistics.RequisitionUtility");
                var catalog = AccessTools.TypeByName("MIM40kFactions.Logistics.RequisitionCatalogDef");
                var entry = AccessTools.TypeByName("MIM40kFactions.Logistics.RequisitionEntry");
                if (util == null || catalog == null || entry == null) return false;
                var args = new[] { typeof(Pawn), catalog, entry };
                var status = AccessTools.Method(util, "Status", args);
                var request = AccessTools.Method(util, "Request", args);
                rulesGetter = AccessTools.PropertyGetter("ColonyTogether.OwnershipContext:Rules");
                var data = AccessTools.TypeByName("ColonyTogether.SettlementData");
                activeGetter = data == null ? null : AccessTools.PropertyGetter(data, "Active");
                var worldGetter = AccessTools.PropertyGetter("ColonyTogether.ColonyClocks:WorldNow");
                if (status?.ReturnType != typeof(string) || !status.IsStatic ||
                    request?.ReturnType != typeof(void) || !request.IsStatic ||
                    rulesGetter == null || activeGetter?.ReturnType != typeof(bool) ||
                    worldGetter?.ReturnType != typeof(int))
                    return false;
                worldNow = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), worldGetter);
                var clocks = worldGetter.DeclaringType;
                independentClocks = AccessTools.PropertyGetter(clocks, "Host").CreateDelegate<Func<bool>>();
                clocksSynced = AccessTools.Field(clocks, "synced");
                if (clocksSynced?.IsStatic != true || clocksSynced.FieldType != typeof(bool)) return false;
                clockOf = AccessTools.Method(clocks, "Of", new[] { typeof(Map) }).CreateDelegate<Func<Map, object>>();
                mapTick = AccessTools.Method(clocks, "MapTick", new[] { typeof(Map) }).CreateDelegate<Func<Map, int>>();
                var nativeReady = AccessTools.PropertyGetter(util, "Ready");
                var prune = AccessTools.Method(util, "Prune", new[] { typeof(Dictionary<string, int>) });
                catalogsGetter = AccessTools.PropertyGetter(util, "Catalogs");
                catalogEntries = AccessTools.Field(catalog, "entries");
                entryThing = AccessTools.Field(entry, "thing");
                cooldownDays = AccessTools.Field(entry, "cooldownDays");
                entryKey = AccessTools.Method(entry, "Key", new[] { catalog });
                if (prune?.IsStatic != true || catalogsGetter?.IsStatic != true || catalogEntries == null ||
                    entryThing == null || cooldownDays?.FieldType != typeof(float) || entryKey?.ReturnType != typeof(string) ||
                    nativeReady?.ReturnType != typeof(Dictionary<string, int>) ||
                    !Matches(PatchProcessor.GetOriginalInstructions(status), nativeReady, true) ||
                    !Matches(PatchProcessor.GetOriginalInstructions(request), nativeReady, false))
                {
                    Log.Warning("[MPCompat_WH40k] Requisition cooldown IL changed; separate-colony requests will be refused.");
                    return false;
                }
                nativeDictionary = nativeReady.CreateDelegate<Func<Dictionary<string, int>>>();
                // Keep the persistent ledger authoritative even if CT's view
                // heuristics encounter this field through a dialog read.
                string hostField = Multiplayer.RegisterHostField(typeof(RequisitionCooldownStore), "ready");
                if (string.IsNullOrEmpty(hostField) || Startup.IsRefused(hostField))
                    return false;
                foreach (string field in new[] { "gate", "keys", "values", "pending", "retryDelay", "beforePrune", "deferredLegacy", "initialized" })
                {
                    string declaration = Multiplayer.RegisterLocalField(typeof(RequisitionCooldownStore), field);
                    if (string.IsNullOrEmpty(declaration) || Startup.IsRefused(declaration))
                        return false;
                }
                harmony.Patch(prune, prefix: new HarmonyMethod(typeof(RequisitionCooldownSync), nameof(BeforePrune)));
                harmony.Patch(status,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RequisitionCooldownSync), nameof(StatusPrefix))),
                    transpiler: new HarmonyMethod(AccessTools.Method(typeof(RequisitionCooldownSync), nameof(RewriteStatus))));
                harmony.Patch(request,
                    transpiler: new HarmonyMethod(AccessTools.Method(typeof(RequisitionCooldownSync), nameof(RewriteRequest))));
                installed = true;
                return true;
            }
            catch (Exception ex)
            {
                harmony.UnpatchAll(HarmonyId);
                Log.Warning("[MPCompat_WH40k] Scoped requisition cooldown installation failed: " + ex.Message);
                return false;
            }
        }

        private static bool Matches(IEnumerable<CodeInstruction> source, MethodInfo nativeReady, bool status)
        {
            var code = source.ToList();
            return code.Count(i => i.Calls(nativeReady)) == 1 &&
                code.Count(i => i.Calls(nativeRead)) == (status ? 1 : 0) &&
                code.Count(i => i.Calls(nativeWrite)) == (status ? 0 : 1) &&
                code.Count(i => i.Calls(nativeTicks)) == (status ? 2 : 1);
        }

        internal static bool? Separation
        {
            get
            {
                if (!Multiplayer.InSession) return false;
                if (rulesGetter == null || activeGetter?.ReturnType != typeof(bool)) return null;
                object rules = rulesGetter.Invoke(null, null);
                // No Rules yet during join: fail closed, never use global state.
                return rules == null ? null : (bool)activeGetter.Invoke(rules, null);
            }
        }

        // Snapshot only. Never suppress native pruning or edit the original.
        private static void BeforePrune(Dictionary<string, int> __0)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit && __0?.Count > 0)
                RequisitionCooldownStore.Of?.CaptureBeforePrune(__0);
        }

        internal static bool SeparateMode => Separation != false;

        internal static Dictionary<string, int> NativeReady() => nativeDictionary();
        internal static int WorldNow() => worldNow();

        private static IEnumerable<int?> HomeTicks()
        {
            foreach (var map in Find.Maps)
            {
                // IsPlayerHome may be evaluated in a single faction's scope.
                if (map.IsPlayerHome || (map.Parent?.Faction?.IsPlayer == true && map.Parent.def.canBePlayerHome))
                    yield return clockOf(map) == null ? null : mapTick(map);
            }
        }

        internal static int? LegacyClock(int world, out bool ambiguous)
        {
            ambiguous = false;
            if (!independentClocks()) return world;
            // WorldNow still falls back to the ambient manager during CT startup.
            if (!(bool)clocksSynced.GetValue(null)) return null;
            int? oldest = null;
            foreach (int? tick in HomeTicks())
            {
                if (!tick.HasValue) return null;
                if (oldest.HasValue && oldest != tick) ambiguous = true;
                oldest = Math.Min(oldest ?? tick.Value, tick.Value);
            }
            return oldest; // Wait for the host to have a usable home clock.
        }

        // Old saves carry neither map nor owner. With divergent homes prefer
        // the longest remaining wait, bounded by one configured native cycle.
        internal static Dictionary<string, int> CooldownLimits()
        {
            var limits = new Dictionary<string, int>();
            foreach (object catalog in (IEnumerable)catalogsGetter.Invoke(null, null))
            {
                if (catalogEntries.GetValue(catalog) is not IEnumerable entries) continue;
                foreach (object entry in entries)
                {
                    if (entry == null || entryThing.GetValue(entry) is not ThingDefCountClass { thingDef: not null }) continue;
                    string key = (string)entryKey.Invoke(entry, new[] { catalog });
                    int ticks = Math.Max(1, (int)Math.Ceiling((float)cooldownDays.GetValue(entry) * 60000f));
                    limits[key] = Math.Max(limits.GetValueOrDefault(key), ticks);
                }
            }
            return limits;
        }

        internal static int Owner(Pawn pawn) =>
            pawn == null ? 0 : Math.Max(0, Multiplayer.ThingColony(pawn));

        internal static bool CanRequest(Pawn pawn)
        {
            bool? separated = Separation;
            if (separated != true) return separated == false;
            return installed && Owner(pawn) > 0 && RequisitionCooldownStore.Of?.EnsureMigrated() == true &&
                (!Multiplayer.IsHost || !independentClocks() || (bool)clocksSynced.GetValue(null));
        }

        private static bool StatusPrefix(Pawn pawn, ref string __result)
        {
            if (CanRequest(pawn)) return true;
            __result = "Requisition ownership or cooldown data is not available yet.";
            return false;
        }

        private static IEnumerable<CodeInstruction> RewriteStatus(IEnumerable<CodeInstruction> instructions)
            => Rewrite(instructions, true);

        private static IEnumerable<CodeInstruction> RewriteRequest(IEnumerable<CodeInstruction> instructions)
            => Rewrite(instructions, false);

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source, bool status)
        {
            var code = source.ToList();
            MethodInfo target = status ? nativeRead : nativeWrite;
            MethodInfo replacement = AccessTools.Method(typeof(RequisitionCooldownSync), status ? nameof(ReadReady) : nameof(WriteReady));
            MethodInfo clock = AccessTools.Method(typeof(RequisitionCooldownSync), nameof(Now));
            if (code.Count(i => i.Calls(target)) != 1 || code.Count(i => i.Calls(nativeTicks)) != (status ? 2 : 1))
                throw new InvalidOperationException("Requisition cooldown call sites changed.");
            foreach (var instruction in code)
            {
                if (instruction.Calls(target))
                {
                    // Preserve existing stack (native dictionary, key, value/out value)
                    // and append the actual requester, which is argument zero.
                    var loadPawn = new CodeInstruction(OpCodes.Ldarg_0);
                    loadPawn.labels.AddRange(instruction.labels);
                    loadPawn.blocks.AddRange(instruction.blocks);
                    yield return loadPawn;
                    yield return new CodeInstruction(OpCodes.Call, replacement);
                }
                else if (instruction.Calls(nativeTicks))
                {
                    // Use one world clock for group-wide cooldowns: two maps in
                    // the same colony can advance at different speeds in CT.
                    var tick = new CodeInstruction(OpCodes.Call, clock);
                    tick.labels.AddRange(instruction.labels);
                    tick.blocks.AddRange(instruction.blocks);
                    yield return tick;
                }
                else yield return instruction;
            }
        }

        internal static bool ReadReady(Dictionary<string, int> native, string key, out int value, Pawn pawn)
        {
            if (!SeparateMode) return native.TryGetValue(key, out value);
            value = 0;
            return RequisitionCooldownStore.Of?.TryGet(Owner(pawn), key, out value) == true;
        }

        internal static void WriteReady(Dictionary<string, int> native, string key, int value, Pawn pawn)
        {
            if (!SeparateMode)
                native[key] = value;
            else if (Multiplayer.IsHost)
                RequisitionCooldownStore.Of?.Record(Owner(pawn), key, value);
        }

        internal static int Now(TickManager manager) => SeparateMode ? worldNow() : manager.TicksGame;
    }
}
