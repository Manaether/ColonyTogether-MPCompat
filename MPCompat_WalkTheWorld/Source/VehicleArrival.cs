using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WalkTheWorld;

internal static class VehicleArrival
{
    private sealed class Arrival
    {
        internal readonly Map Map;
        internal readonly Dictionary<Pawn,Func<IntVec3,bool>> Routes = new();
        internal Arrival(Map map) => Map = map;
    }

    [ThreadStatic] private static Arrival current;
    private static FieldInfo mode, validator;
    private static MethodInfo nearest;
    private static readonly ConditionalWeakTable<Pawn,VehicleRoutes.RefreshWindow> reports = new();
    private static readonly MethodInfo spawn = AccessTools.DeclaredMethod(typeof(GenSpawn), nameof(GenSpawn.Spawn),
        new[]{typeof(Thing),typeof(IntVec3),typeof(Map),typeof(Rot4),typeof(WipeMode),typeof(bool),typeof(bool)});

    private static bool Host => UnityData.IsInMainThread && Multiplayer.InSession && Multiplayer.IsHost &&
        Scribe.mode == LoadSaveMode.Inactive;

    internal static void Install(Harmony harmony)
    {
        var entry = AccessTools.TypeByName("Vehicles.World.EnterMapUtilityVehicles");
        var parameters = entry.GetNestedType("SpawnParams");
        mode = AccessTools.Field(parameters,"enterMode");
        validator = AccessTools.Field(parameters,"extraCellValidator");
        var enter = AccessTools.DeclaredMethod(entry,"EnterMap",
            new[]{AccessTools.TypeByName("Vehicles.World.VehicleCaravan"),typeof(Map),parameters.MakeByRefType()});
        var place = AccessTools.DeclaredMethod(entry,"SpawnCaravanPawns");
        var option = AccessTools.DeclaredMethod(AccessTools.TypeByName("Vehicles.FloatMenuOptionProvider_OrderVehicle"),
            "GetSingleOption",new[]{typeof(FloatMenuContext)});
        nearest = AccessTools.DeclaredMethod(AccessTools.TypeByName("Vehicles.PathingHelper"),
            "TryFindNearestStandableCell",new[]{AccessTools.TypeByName("Vehicles.VehiclePawn"),
            typeof(IntVec3),typeof(IntVec3).MakeByRefType(),typeof(float)});
        if (mode == null || validator == null || option == null || enter == null || place == null ||
            nearest == null || PatchProcessor.GetOriginalInstructions(option).Count(i=>i.Calls(nearest)) != 1 ||
            PatchProcessor.GetOriginalInstructions(place).Count(i=>i.Calls(spawn)) != 1)
            throw new MissingMethodException("Unexpected Vehicle Framework arrival methods");
        HarmonyMethod Patch(string name) => new(typeof(VehicleArrival),name);
        try
        {
            harmony.Patch(enter,prefix:Patch(nameof(Begin)),finalizer:Patch(nameof(End)));
            harmony.Patch(place,transpiler:Patch(nameof(ReplaceSpawn)));
            harmony.Patch(option,transpiler:Patch(nameof(ReplaceLookup)));
        }
        catch
        {
            foreach (var method in new[]{enter,place,option})
                harmony.Unpatch(method,HarmonyPatchType.All,harmony.Id);
            throw;
        }
    }

    // Only ordinary land arrivals. Custom validators, boats, centre spawns and raids
    // retain VF's own placement. Save the previous context for nested map entries.
    private static void Begin(Caravan __0, Map __1, object[] __args, out Arrival __state)
    {
        __state = current;
        current = null;
        try
        {
            if (!Host || __1==null || __1.Disposed || __0?.Faction?.def?.isPlayer != true ||
                __1.ParentFaction != __0.Faction || mode.GetValue(__args[2]) is not CaravanEnterMode.Edge ||
                validator.GetValue(__args[2]) != null) return;
            var vehicles = __0.pawns.InnerListForReading.Where(VehicleTravel.Is).ToList();
            if (vehicles.Count==0 || vehicles.Any(p=>p.Faction!=__0.Faction || !VehicleTravel.Ground(p))) return;
            var arrival = new Arrival(__1);
            foreach (var group in vehicles.GroupBy(v=>v.def))
                if (VehicleRoutes.Prepare(group.First(),__1,true,out var route))
                    foreach (var pawn in group) arrival.Routes.Add(pawn,route);
            current = arrival;
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void End(Arrival __state) => current = __state;

    // Change only the single call inside VF's caravan spawner, after its per-pawn
    // randomization and clamp. Never patch global GenSpawn or spawn a second time.
    private static IEnumerable<CodeInstruction> ReplaceSpawn(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var i in instructions)
        {
            if (i.Calls(spawn)) i.operand = AccessTools.DeclaredMethod(typeof(VehicleArrival),nameof(Spawn));
            yield return i;
        }
    }

    private static Thing Spawn(Thing thing, IntVec3 loc, Map map, Rot4 rot, WipeMode wipe, bool reload, bool forbid)
    {
        try
        {
            if (current != null && current.Map == map && !reload && thing is Pawn pawn &&
                current.Routes.TryGetValue(pawn,out var route))
            {
                // Search starts with VF's own clamped cell. Check the full rotated
                // footprint even when the centre is in the correct room.
                var candidate = VehicleTravel.ClearLanding(pawn,map,loc,rot,route,true);
                // The native caravan can already have landed other pawns. Leave VF
                // in control if no verified local alternative exists.
                if (candidate.IsValid) loc = candidate;
            }
        }
        catch (Exception ex) { Warn(ex); }
        return GenSpawn.Spawn(thing,loc,map,rot,wipe,reload,forbid);
    }

    // Intercept only the single-vehicle menu's cell lookup, not AI, path followers,
    // CT replay or other mods' final decision to allow/disable the option.
    private static IEnumerable<CodeInstruction> ReplaceLookup(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var i in instructions)
        {
            if (i.Calls(nearest)) i.operand = AccessTools.DeclaredMethod(typeof(VehicleArrival),nameof(Lookup));
            yield return i;
        }
    }

    internal static bool Lookup(Pawn pawn, IntVec3 cell, out IntVec3 result, float radius)
    {
        var args = new object[]{pawn,cell,IntVec3.Invalid,radius};
        bool found = nearest.Invoke(null,args) is true;
        result = (IntVec3)args[2];
        if (found || pawn == null || !UnityData.IsInMainThread || !Multiplayer.InSession || !Multiplayer.IsHost)
            return found;
        try
        {
            void Report(string reason)
            {
                if (reports.GetOrCreateValue(pawn).Claim(Environment.TickCount64))
                    Log.Message($"[MPCompat_WalkTheWorld] {pawn.def.defName} route retry skipped at {pawn.Position} " +
                        $"toward {cell}: {reason}.");
            }
            if (Scribe.mode != LoadSaveMode.Inactive) { Report("saving or loading"); return false; }
            if (!pawn.Spawned || pawn.Faction?.def?.isPlayer != true) return false;
            if (!VehicleTravel.Driving(pawn)) { Report("vehicle not driving"); return false; }
            if (!cell.InBounds(pawn.Map) || !VehicleRoutes.Prepare(pawn,pawn.Map,false,out _,Report)) return false;
            // Repeat the exact query once. VF still validates the resulting cell and
            // ColonyTogether still decides whether to accept the original order.
            bool recovered = nearest.Invoke(null,args) is true;
            Log.Message($"[MPCompat_WalkTheWorld] Refreshed vehicle routes on map {pawn.Map.uniqueID} for " +
                $"{pawn.def.defName} at {pawn.Position} toward {cell}. VF found a reachable destination on retry: {recovered}.");
            if (!recovered) return false;
            result = (IntVec3)args[2];
            return true;
        }
        catch (Exception ex) { Warn(ex); }
        return false;
    }

    private static void Warn(Exception ex) =>
        Log.WarningOnce("[MPCompat_WalkTheWorld] Retained Vehicle Framework behavior during route recovery. " +
            ex.GetBaseException().Message, 681530421);
}
