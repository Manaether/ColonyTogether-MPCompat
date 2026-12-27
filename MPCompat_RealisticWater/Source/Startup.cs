using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_RealisticWater
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.realisticwater";
        private const string TargetPackageId = "HoloceneHorror.RealisticRivers";
        private const float ForceBuildTime = -1000f;

        private static readonly HashSet<string> SavedFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "soak",
            "storm",
            "deltaDone"
        };

        private static Type mapCompType;

        private static FieldInfo dirtyField;
        private static FieldInfo hasBuiltOnceField;
        private static FieldInfo anyWaterField;
        private static FieldInfo lastBuildField;
        private static FieldInfo globalsDirtyField;
        private static FieldInfo cellSigField;
        private static FieldInfo paintSigField;
        private static FieldInfo buildJobField;
        private static FieldInfo fieldTexField;
        private static FieldInfo flowTexField;
        private static FieldInfo cellsTexField;
        private static FieldInfo dirtyCellsField;
        private static FieldInfo suppressingDirtyField;
        private static FieldInfo mapRemovedField;
        private static FieldInfo bedTexField;
        private static FieldInfo anyRiverField;
        private static FieldInfo floodFlowField;

        // A failed GPU upload must not trigger an endless build loop.
        private sealed class Recovery
        {
            public bool Attempted;
            public bool Warned;
            public float RetryAfter;
        }

        private static readonly ConditionalWeakTable<MapComponent, Recovery> recoveries = new();
        private static FieldInfo mapDrawerMapField;

        private static MethodInfo markDirtyMethod;

        private static ulong cachedTerrainMask;

        [ThreadStatic]
        private static int updateDepth;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 6)
                return;

            mapCompType = AccessTools.TypeByName("RealisticRivers.MapComponent_Rivers");
            if (mapCompType == null)
                return;

            if (!ResolveMembers(
                out MethodInfo mapComponentUpdateMethod,
                out MethodInfo exposeDataMethod,
                out MethodInfo unblendMethod,
                out MethodInfo mapMeshDirtyMethod))
            {
                Log.Error("[MPCompat_RealisticWater] Expected RealisticRivers.MapComponent_Rivers members are missing; hooks were not installed.");
                return;
            }

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            string cacheResult = Multiplayer.RegisterLocalCache(
                mapCompType,
                new[] { "dirty" },
                OnReplicaRebuild,
                OnReplicaCellChanged);
            if (!string.IsNullOrEmpty(cacheResult) && cacheResult.StartsWith("refused|", StringComparison.Ordinal))
            {
                Log.Warning("[MPCompat_RealisticWater] RegisterLocalCache refused: " + cacheResult);
            }

            int localFields = RegisterLocalInstanceFields();
            int localStatics = RegisterLocalStaticFields();

            ApplyPatches(mapComponentUpdateMethod, exposeDataMethod, unblendMethod, mapMeshDirtyMethod);

            Log.Message($"[MPCompat_RealisticWater] Installed hooks (localFields={localFields}, localStatics={localStatics}).");
        }

        private static bool ResolveMembers(
            out MethodInfo mapComponentUpdateMethod,
            out MethodInfo exposeDataMethod,
            out MethodInfo unblendMethod,
            out MethodInfo mapMeshDirtyMethod)
        {
            dirtyField = AccessTools.Field(mapCompType, "dirty");
            hasBuiltOnceField = AccessTools.Field(mapCompType, "hasBuiltOnce");
            anyWaterField = AccessTools.Field(mapCompType, "anyWater");
            lastBuildField = AccessTools.Field(mapCompType, "lastBuild");
            globalsDirtyField = AccessTools.Field(mapCompType, "globalsDirty");
            cellSigField = AccessTools.Field(mapCompType, "cellSig");
            paintSigField = AccessTools.Field(mapCompType, "paintSig");
            buildJobField = AccessTools.Field(mapCompType, "buildJob");
            fieldTexField = AccessTools.Field(mapCompType, "field");
            flowTexField = AccessTools.Field(mapCompType, "flow");
            cellsTexField = AccessTools.Field(mapCompType, "cells");
            dirtyCellsField = AccessTools.Field(mapCompType, "dirtyCells");
            suppressingDirtyField = AccessTools.Field(mapCompType, "suppressingDirty");
            mapRemovedField = AccessTools.Field(mapCompType, "mapRemoved");
            bedTexField = AccessTools.Field(mapCompType, "bed");
            anyRiverField = AccessTools.Field(mapCompType, "anyRiver");
            floodFlowField = AccessTools.Field(mapCompType, "prevHasFlowFlood");
            mapDrawerMapField = AccessTools.Field(typeof(MapDrawer), "map");

            markDirtyMethod = AccessTools.Method(mapCompType, "MarkDirty", Type.EmptyTypes);
            mapComponentUpdateMethod = AccessTools.Method(mapCompType, "MapComponentUpdate", Type.EmptyTypes);
            exposeDataMethod = AccessTools.Method(mapCompType, "ExposeData", Type.EmptyTypes);
            unblendMethod = AccessTools.Method(mapCompType, "Unblend", new[] { typeof(IntVec3) });
            mapMeshDirtyMethod = AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.MapMeshDirty), new[] { typeof(IntVec3), typeof(ulong) });

            return dirtyField != null
                && anyWaterField != null
                && lastBuildField != null
                && globalsDirtyField != null
                && cellSigField != null
                && paintSigField != null
                && fieldTexField != null
                && markDirtyMethod != null
                && mapComponentUpdateMethod != null;
        }

        private static int RegisterLocalInstanceFields()
        {
            int count = 0;
            FieldInfo[] fields = mapCompType.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (FieldInfo field in fields)
            {
                if (field.IsLiteral || SavedFields.Contains(field.Name))
                    continue;

                if (!IsSyncableUnsavedType(field.FieldType))
                    continue;

                string result = Multiplayer.RegisterLocalField(mapCompType, field.Name);
                if (!string.IsNullOrEmpty(result) && result.StartsWith("refused|", StringComparison.Ordinal))
                {
                    Log.Warning($"[MPCompat_RealisticWater] RegisterLocalField({field.Name}) refused: {result}");
                    continue;
                }

                count++;
            }

            return count;
        }

        private static int RegisterLocalStaticFields()
        {
            int count = 0;
            FieldInfo[] fields = mapCompType.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (FieldInfo field in fields)
            {
                if (field.IsLiteral || field.IsDefined(typeof(ThreadStaticAttribute), inherit: false))
                    continue;

                if (field.Name != "ActiveHostMap" && !IsStaticRefCandidate(field.FieldType))
                    continue;

                string result = Multiplayer.RegisterLocalStaticField(mapCompType, field.Name);
                if (!string.IsNullOrEmpty(result) && result.StartsWith("refused|", StringComparison.Ordinal))
                {
                    Log.Warning($"[MPCompat_RealisticWater] RegisterLocalStaticField({field.Name}) refused: {result}");
                    continue;
                }

                count++;
            }

            return count;
        }

        private static bool IsSyncableUnsavedType(Type type)
        {
            Type nullableUnderlying = Nullable.GetUnderlyingType(type);
            if (nullableUnderlying != null)
                return IsSyncableUnsavedType(nullableUnderlying);

            if (type.IsPrimitive || type.IsEnum
                || type == typeof(string)
                || type == typeof(IntVec3)
                || type == typeof(IntVec2)
                || type == typeof(Vector2)
                || type == typeof(Vector3)
                || type == typeof(Vector4)
                || type == typeof(Color)
                || type == typeof(Color32)
                || type == typeof(CellRect)
                || type == typeof(IntRange)
                || type == typeof(FloatRange))
            {
                return true;
            }

            if (typeof(Def).IsAssignableFrom(type) || typeof(ILoadReferenceable).IsAssignableFrom(type))
                return true;

            if (!type.IsGenericType)
                return false;

            Type genericDef = type.GetGenericTypeDefinition();
            return genericDef == typeof(List<>)
                || genericDef == typeof(HashSet<>)
                || genericDef == typeof(Dictionary<,>);
        }

        private static bool IsStaticRefCandidate(Type type)
        {
            if (!type.IsValueType && typeof(ILoadReferenceable).IsAssignableFrom(type))
                return true;

            if (!type.IsGenericType)
                return false;

            Type genericDef = type.GetGenericTypeDefinition();
            if (genericDef != typeof(List<>) && genericDef != typeof(HashSet<>) && genericDef != typeof(Dictionary<,>))
                return false;

            foreach (Type arg in type.GetGenericArguments())
            {
                if (!arg.IsValueType && typeof(ILoadReferenceable).IsAssignableFrom(arg))
                    return true;
            }

            return false;
        }

        private static void ApplyPatches(
            MethodInfo mapComponentUpdateMethod,
            MethodInfo exposeDataMethod,
            MethodInfo unblendMethod,
            MethodInfo mapMeshDirtyMethod)
        {
            var harmony = new Harmony(HarmonyId);

            if (unblendMethod != null)
            {
                harmony.Patch(unblendMethod,
                    prefix: new HarmonyMethod(typeof(Startup), nameof(Unblend_Prefix)));
            }

            harmony.Patch(mapComponentUpdateMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(MapComponentUpdate_Prefix)),
                finalizer: new HarmonyMethod(typeof(Startup), nameof(MapComponentUpdate_Finalizer)));

            if (exposeDataMethod != null)
            {
                harmony.Patch(exposeDataMethod,
                    postfix: new HarmonyMethod(typeof(Startup), nameof(ExposeData_Postfix)));
            }

            if (mapMeshDirtyMethod != null && mapDrawerMapField != null)
            {
                harmony.Patch(mapMeshDirtyMethod,
                    postfix: new HarmonyMethod(typeof(Startup), nameof(MapMeshDirty_Postfix)));
            }
        }

        private static void OnReplicaRebuild(object component)
        {
            if (component is MapComponent mc && mapCompType.IsInstanceOfType(mc))
            {
                recoveries.Remove(mc);
                ForceFullRebuild(mc);
            }
        }

        private static void OnReplicaCellChanged(object component, int x, int z)
        {
            if (!(component is MapComponent mc) || !mapCompType.IsInstanceOfType(mc) || mc.map == null)
                return;

            var cell = new IntVec3(x, 0, z);
            if (cell.InBounds(mc.map))
            {
                MarkClientCellDirty(mc, cell);
            }
        }

        private static void ForceFullRebuild(MapComponent comp)
        {
            if (comp == null || comp.map == null || IsMapRemoved(comp))
                return;

            cellSigField.SetValue(comp, null);
            paintSigField.SetValue(comp, null);
            lastBuildField.SetValue(comp, ForceBuildTime);
            globalsDirtyField.SetValue(comp, true);

            // Native wet-to-dry cleanup needs the previous global owner.
            markDirtyMethod.Invoke(comp, null);
        }

        private static void MarkClientCellDirty(MapComponent comp, IntVec3 cell)
        {
            if (comp == null || comp.map == null || IsMapRemoved(comp))
                return;

            if (suppressingDirtyField != null && (bool)suppressingDirtyField.GetValue(comp))
                return;

            if (!(dirtyCellsField?.GetValue(comp) is HashSet<int> dirtyCells))
                return;

            int index = comp.map.cellIndices.CellToIndex(cell);
            if (dirtyCells.Add(index))
            {
                dirtyField.SetValue(comp, true);
                if (recoveries.TryGetValue(comp, out var state))
                    state.Attempted = false;
            }
        }

        private static bool IsMapRemoved(MapComponent comp)
        {
            return mapRemovedField != null && (bool)mapRemovedField.GetValue(comp);
        }

        private static bool Missing(MapComponent comp, FieldInfo field)
        {
            if (field == null)
                return false;
            var tex = field.GetValue(comp) as Texture2D;
            return tex == null || (comp.map != null &&
                (tex.width != comp.map.Size.x || tex.height != comp.map.Size.z));
        }

        private static bool IsCoreTextureMissing(MapComponent comp)
        {
            // PaintAndIceCore releases flow for still water and keeps it during floods.
            bool needsFlow = anyRiverField?.GetValue(comp) is true || floodFlowField?.GetValue(comp) is true;
            return Missing(comp, fieldTexField) || Missing(comp, cellsTexField)
                || Missing(comp, bedTexField) || (needsFlow && Missing(comp, flowTexField));
        }

        private static void CheckRecovery(MapComponent comp, float now)
        {
            if (buildJobField?.GetValue(comp) != null || (bool)dirtyField.GetValue(comp)
                || hasBuiltOnceField?.GetValue(comp) is false)
                return;

            if (!(bool)anyWaterField.GetValue(comp) || !IsCoreTextureMissing(comp))
            {
                if (recoveries.Remove(comp))
                    globalsDirtyField.SetValue(comp, true);
                return;
            }

            var state = recoveries.GetOrCreateValue(comp);
            if (now < state.RetryAfter)
                return;
            if (state.Attempted)
            {
                if (!state.Warned)
                {
                    state.Warned = true;
                    Log.Warning($"[MPCompat_RealisticWater] Water textures still incomplete on map {comp.map.uniqueID} after rebuild. Waiting for terrain or replica changes.");
                }
                return;
            }

            state.Attempted = true;
            state.RetryAfter = now + 5f;
            ForceFullRebuild(comp);
        }

        private static bool Unblend_Prefix()
        {
            return !Multiplayer.InSession || Multiplayer.IsHost;
        }

        private static void MapComponentUpdate_Prefix(MapComponent __instance, out bool __state)
        {
            __state = false;
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return;

            updateDepth++;
            __state = true;

            if (__instance.map == null || __instance.map != Current.Game?.CurrentMap || IsMapRemoved(__instance))
                return;

            if ((float)lastBuildField.GetValue(__instance) > Time.realtimeSinceStartup)
            {
                lastBuildField.SetValue(__instance, ForceBuildTime);
            }

            CheckRecovery(__instance, Time.realtimeSinceStartup);
        }

        private static void MapComponentUpdate_Finalizer(bool __state)
        {
            if (__state)
            {
                updateDepth--;
            }
        }

        private static void ExposeData_Postfix(MapComponent __instance)
        {
            if (Scribe.mode != LoadSaveMode.PostLoadInit
                || !Multiplayer.InSession
                || Multiplayer.IsHost
                || __instance == null)
            {
                return;
            }

            bool hasBuilt = hasBuiltOnceField != null && (bool)hasBuiltOnceField.GetValue(__instance);
            bool needsRecovery = (bool)anyWaterField.GetValue(__instance)
                && IsCoreTextureMissing(__instance);

            if (!hasBuilt || needsRecovery)
            {
                ForceFullRebuild(__instance);
            }
        }

        private static void MapMeshDirty_Postfix(MapDrawer __instance, IntVec3 loc, ulong dirtyFlags)
        {
            if (updateDepth > 0 || !Multiplayer.InSession || Multiplayer.IsHost)
                return;

            ulong terrainMask = GetTerrainMask();
            if (terrainMask == 0UL || (dirtyFlags & terrainMask) == 0UL)
                return;

            var map = mapDrawerMapField.GetValue(__instance) as Map;
            if (map == null || !loc.InBounds(map))
                return;

            MapComponent comp = FindRiverComponent(map);
            if (comp != null)
            {
                MarkClientCellDirty(comp, loc);
            }
        }

        private static ulong GetTerrainMask()
        {
            if (cachedTerrainMask != 0UL)
                return cachedTerrainMask;

            MapMeshFlagDef terrainFlag = MapMeshFlagDefOf.Terrain;
            if (terrainFlag != null)
            {
                cachedTerrainMask = terrainFlag;
            }

            return cachedTerrainMask;
        }

        private static MapComponent FindRiverComponent(Map map)
        {
            List<MapComponent> components = map.components;
            if (components == null)
                return null;

            for (int i = 0; i < components.Count; i++)
            {
                MapComponent comp = components[i];
                if (comp != null && mapCompType.IsInstanceOfType(comp))
                    return comp;
            }

            return null;
        }
    }
}
