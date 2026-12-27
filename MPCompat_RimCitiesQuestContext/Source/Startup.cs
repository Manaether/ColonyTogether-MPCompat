using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_RimCitiesQuestContext
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string Id = "mpcompat.rimcities.questcontext";
        private static Type workerType;
        private static FieldInfo questField, worldField, successField, homeField;
        private static MethodInfo activeGetter, incidentColonyGetter, incidentMapGetter;

        // Native incident workers are definition-singletons. Hold the lock
        // through cache lookup, generation, execution and native letter creation.
        private static readonly ConditionalWeakTable<object, Candidate> Candidates = new();
        private sealed class Candidate
        {
            internal World World;
            internal Faction Faction;
            internal Map Home;
        }
        private sealed class Scope
        {
            internal object Worker;
            internal Candidate Candidate;
            internal Scope Previous;
            internal bool Locked;
        }
        [ThreadStatic] private static Scope current;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11) return;
            if (!Bind())
            {
                Log.Warning("[MPCompat_RimCitiesQuestContext] Native bindings changed; nothing patched.");
                return;
            }

            var baseType = workerType.BaseType;
            var questType = homeField.DeclaringType;
            var cache = AccessTools.DeclaredMethod(baseType, "UpdateCache", new[] { typeof(IncidentParms) });
            var can = AccessTools.DeclaredMethod(baseType, "CanFireNowSub", new[] { typeof(IncidentParms) });
            var execute = AccessTools.DeclaredMethod(baseType, "TryExecuteWorker", new[] { typeof(IncidentParms) });
            var check = AccessTools.DeclaredMethod(workerType, "CheckIncident", new[] { typeof(IncidentParms) });
            var start = AccessTools.DeclaredMethod(workerType, "StartIncident", new[] { typeof(IncidentParms) });
            var home = AccessTools.DeclaredMethod(questType, "UpdateHome", Type.EmptyTypes);
            if (new[] { cache, can, execute, check, start, home }.Any(m => m == null))
            {
                Log.Warning("[MPCompat_RimCitiesQuestContext] Native methods changed; nothing patched.");
                return;
            }

            var h = new Harmony(Id);
            try
            {
                foreach (var method in new[] { can, execute, check, start })
                    h.Patch(method, prefix: Hook(nameof(BoolPrefix)), finalizer: Hook(nameof(Release)));
                h.Patch(cache, prefix: Hook(nameof(CachePrefix)), finalizer: Hook(nameof(Release)));
                h.Patch(home, prefix: Hook(nameof(HomePrefix)));
                Multiplayer.RegisterCompatibilityFor(typeof(Startup), "cabbage.rimcities");
                Log.Message("[MPCompat_RimCitiesQuestContext] Scoped quest incident cache and home selection installed.");
            }
            catch (Exception ex)
            {
                h.UnpatchAll(Id);
                Log.Error("[MPCompat_RimCitiesQuestContext] Installation rolled back: " + ex.Message);
            }
        }

        private static HarmonyMethod Hook(string name) =>
            new HarmonyMethod(AccessTools.Method(typeof(Startup), name)) { priority = Priority.First };

        private static bool Bind()
        {
            workerType = AccessTools.TypeByName("Cities.IncidentWorker_Quest");
            var quest = AccessTools.TypeByName("Cities.Quest");
            var factionType = AccessTools.TypeByName("ColonyTogether.ColonyFactions");
            var incidentType = AccessTools.TypeByName("ColonyTogether.ColonyIncidents");
            if (workerType == null || quest == null || factionType == null || incidentType == null) return false;
            questField = AccessTools.DeclaredField(workerType, "quest");
            homeField = AccessTools.DeclaredField(quest, "home");
            worldField = AccessTools.DeclaredField(workerType.BaseType, "lastWorld");
            successField = AccessTools.DeclaredField(workerType.BaseType, "lastSuccess");
            activeGetter = AccessTools.PropertyGetter(factionType, "Active");
            incidentColonyGetter = AccessTools.PropertyGetter(incidentType, "Colony");
            incidentMapGetter = AccessTools.PropertyGetter(incidentType, "Map");
            return questField?.FieldType == quest && homeField?.FieldType == typeof(Map)
                && worldField?.FieldType == typeof(World) && successField?.FieldType == typeof(bool)
                && activeGetter?.ReturnType == typeof(bool)
                && incidentColonyGetter?.ReturnType == typeof(Faction)
                && incidentMapGetter?.ReturnType == typeof(Map);
        }

        private static bool Active() => Multiplayer.InSession &&
            activeGetter != null && (bool)activeGetter.Invoke(null, null);

        // A map owned by another colony is not a fallback. Only a native,
        // explicitly scoped shared-map incident may use that map.
        private static bool OwnHome(Map map, Faction owner, Map scopedMap, Faction scopedOwner)
        {
            if (map == null || map.Disposed || map.ParentFaction?.def?.isPlayer != true || owner?.def?.isPlayer != true)
                return false;
            return map.ParentFaction == owner || (map == scopedMap && owner == scopedOwner);
        }

        private static int OwnCapable(Map map, Faction owner)
        {
            return map.mapPawns?.SpawnedPawnsInFaction(owner)
                ?.Count(p => p.IsFreeColonist && !HealthAIUtility.ShouldSeekMedicalRest(p)) ?? 0;
        }

        private static Map ResolveHome(IncidentParms parms, Faction owner, Map scopedMap, Faction scopedOwner)
        {
            if (parms?.target is Map explicitMap)
                return OwnHome(explicitMap, owner, scopedMap, scopedOwner) ? explicitMap : null;
            if (OwnHome(scopedMap, owner, scopedMap, scopedOwner))
                return scopedMap;

            // World-targeted native RimCities incidents have no explicit map.
            // Use only the acting colony's home maps, never CurrentMap.
            return Find.Maps.Where(map => OwnHome(map, owner, null, null))
                .OrderByDescending(map => OwnCapable(map, owner))
                .ThenBy(map => map.uniqueID).FirstOrDefault();
        }

        private static bool Same(Candidate c, World world, Faction faction, Map home) =>
            ReferenceEquals(c.World, world) && ReferenceEquals(c.Faction, faction) &&
            ReferenceEquals(c.Home, home);

        private static void ResetNative(object worker)
        {
            // Setting lastWorld null defeats native same-tick cache even when
            // clocks are identical. Throw away only the worker's candidate;
            // started quests remain in its native world tracker unchanged.
            questField.SetValue(worker, null);
            worldField.SetValue(worker, null);
            successField.SetValue(worker, false);
        }

        private static bool Enter(object worker, IncidentParms parms, out Scope state)
        {
            state = null;
            if (!workerType.IsInstanceOfType(worker) || !Active()) return true;
            if (!Multiplayer.IsHost) return false;

            var candidate = Candidates.GetValue(worker, _ => new Candidate());
            Monitor.Enter(candidate);
            state = new Scope { Worker = worker, Candidate = candidate, Previous = current, Locked = true };
            current = state;
            try
            {
                var scopedOwner = (Faction)incidentColonyGetter.Invoke(null, null);
                var scopedMap = (Map)incidentMapGetter.Invoke(null, null);
                var owner = scopedOwner ?? Faction.OfPlayerSilentFail;
                var home = owner == null ? null : ResolveHome(parms, owner, scopedMap, scopedOwner);
                var world = Find.World;
                if (!Same(candidate, world, owner, home))
                {
                    ResetNative(worker);
                    candidate.World = world;
                    candidate.Faction = owner;
                    candidate.Home = home;
                }

                // No safe home means no valid quest candidate. Do not let
                // StartIncident ignore CheckIncident's result and run anyway.
                if (world == null || home == null || OwnCapable(home, owner) == 0)
                {
                    ResetNative(worker);
                    return false;
                }
                return true;
            }
            catch
            {
                Release(state, null);
                state = null;
                throw;
            }
        }

        private static bool BoolPrefix(object __instance, IncidentParms __0, ref bool __result, out Scope __state)
        {
            bool allowed = Enter(__instance, __0, out __state);
            if (!allowed) __result = false;
            return allowed;
        }

        private static bool CachePrefix(object __instance, IncidentParms __0, out Scope __state) =>
            Enter(__instance, __0, out __state);

        private static Exception Release(Scope __state, Exception __exception)
        {
            if (__state?.Locked == true)
            {
                current = __state.Previous;
                __state.Locked = false;
                try
                {
                    if (__exception != null) ResetNative(__state.Worker);
                }
                finally { Monitor.Exit(__state.Candidate); }
            }
            return __exception;
        }

        private static bool HomePrefix(object __instance)
        {
            // Only override the candidate belonging to the current native
            // worker. A different quest consulted during selection is untouched.
            var scope = current;
            if (scope == null || !ReferenceEquals(questField.GetValue(scope.Worker), __instance)) return true;
            homeField.SetValue(__instance, scope.Candidate.Home);
            return false;
        }
    }
}

