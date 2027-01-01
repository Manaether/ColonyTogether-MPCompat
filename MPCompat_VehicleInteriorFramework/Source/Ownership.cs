using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

internal static class Ownership
{
    private static PropertyInfo progressionGame;
    private static FieldInfo pocketOwners;
    private static FieldInfo closing;
    private static Type interiorComponent;
    private static readonly HashSet<Map> PendingClosures = new();

    internal static void Install(Harmony harmony)
    {
        Type progression = Bridge.Ct("ColonyProgression");
        progressionGame = AccessTools.Property(progression, "Game");
        pocketOwners = AccessTools.Field(Bridge.Ct("ColonyProgressionGame"), "PocketOwners");
        interiorComponent = Bridge.Vif("RVwithPD.InteriorSpaceMapComponent");
        Type vehicleComponent = Bridge.Vif("RVwithPD.CompRVwithPD");
        closing = AccessTools.Field(interiorComponent, "closing");

        OwnershipClock.Install(harmony, vehicleComponent);
        Patch(harmony, AccessTools.Method(Bridge.Ct("ProgressionPocketOrigin"), "Postfix"), prefix: nameof(AllowVanillaPocketHook));
        Patch(harmony, AccessTools.Method(Bridge.Ct("ColonyPocketMapRescue"), "Prefix"), prefix: nameof(AllowVanillaPocketHook));
        Patch(harmony, AccessTools.PropertyGetter(vehicleComponent, "OwnedByPlayer"), postfix: nameof(PlayerOwned));
        Patch(harmony, AccessTools.Method(vehicleComponent, "ReleaseForeignInterior"), prefix: nameof(ReleaseForeign));
        Patch(harmony, AccessTools.Method(vehicleComponent, "initPD"), postfix: nameof(BindComponent));
        Patch(harmony, AccessTools.Method(vehicleComponent, "PostSpawnSetup"), postfix: nameof(BindComponent));
        Patch(harmony, AccessTools.Method(vehicleComponent, "PostDeSpawn"), postfix: nameof(BindComponent));
        Patch(harmony, AccessTools.Method(interiorComponent, "TeleportPawnsClosing"), prefix: nameof(Close));
        Patch(harmony, AccessTools.Method(typeof(PocketMapUtility), nameof(PocketMapUtility.DestroyPocketMap)),
            prefix: nameof(PreventOccupiedDestruction));
        Patch(harmony, AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate)),
            prefix: nameof(ProcessClosures));
    }

    private static void Patch(Harmony harmony, MethodBase target, string prefix = null, string postfix = null)
    {
        if (target == null)
            throw new MissingMethodException("Vehicle interior ownership patch target missing.");
        harmony.Patch(target,
            prefix == null ? null : new HarmonyMethod(typeof(Ownership), prefix) { priority = Priority.First },
            postfix == null ? null : new HarmonyMethod(typeof(Ownership), postfix));
    }

    internal static bool TryClaim(Dictionary<int, int> owners, int mapId, int colony)
    {
        if (colony <= 0)
            return false;
        if (owners.TryGetValue(mapId, out int existing) && existing > 0)
            return existing == colony;
        owners[mapId] = colony;
        return true;
    }

    internal static bool CanEvacuate(int pawnColony, int vehicleColony, int destinationColony)
    {
        int owner = pawnColony > 0 ? pawnColony : vehicleColony;
        return owner > 0 && owner == destinationColony;
    }

    private static Dictionary<int, int> Claims()
    {
        object state = progressionGame?.GetValue(null);
        return state == null ? null : (Dictionary<int, int>)pocketOwners?.GetValue(state);
    }

    internal static int VehicleOwner(Pawn vehicle, Map interior)
    {
        int liveOwner = Bridge.Colony(vehicle?.Faction);
        Dictionary<int, int> claims = Claims();
        if (claims != null && claims.TryGetValue(interior.uniqueID, out int retainedOwner) && retainedOwner > 0)
            return retainedOwner;
        return liveOwner;
    }

    internal static void Bind(Pawn vehicle, Map interior)
    {
        if (!Bridge.Active || !Bridge.Host || vehicle == null || !IsVehicleInterior(interior))
            return;

        int colony = Bridge.Colony(vehicle.Faction);
        Dictionary<int, int> claims = Claims();
        if (claims != null)
            TryClaim(claims, interior.uniqueID, colony);
    }

    private static void BindComponent(ThingComp __instance)
    {
        if (__instance.parent is Pawn vehicle)
            Bind(vehicle, Bridge.Interior(vehicle));
    }

    private static void PlayerOwned(ThingComp __instance, ref bool __result)
    {
        if (!__result && Bridge.Active && Bridge.Colony(__instance.parent?.Faction) > 0)
            __result = true;
    }

    private static bool ReleaseForeign(ThingComp __instance)
    {
        if (!Bridge.Active || __instance.parent is not Pawn vehicle)
            return true;
        Map map = Bridge.Interior(vehicle);
        return map == null || Bridge.Colony(vehicle.Faction) <= 0;
    }

    private static bool IsVehicleInterior(Map map) =>
        map?.PocketMapParent != null && map.generatorDef?.defName == "Furia_InteriorSpace";

    private static bool AllowVanillaPocketHook(Map __0) => !Bridge.Active || !IsVehicleInterior(__0);

    private static bool PreventOccupiedDestruction(Map __0)
    {
        if (!Bridge.Active || !IsVehicleInterior(__0))
            return true;
        return Bridge.Host && UnityData.IsInMainThread && !__0.mapPawns.AllPawns.Any(pawn => !pawn.Dead) && !__0.listerThings.AllThings.Any(IsCargo);
    }

    private static bool Close(MapComponent __instance)
    {
        if (!Bridge.Active)
            return true;
        if (!Bridge.Host || __instance.map is not Map interior)
            return false;

        Pawn vehicle = Bridge.Vehicle(interior);
        if (!(closing.GetValue(__instance) is true) && vehicle != null && !vehicle.Destroyed)
            return false;
        if (!GenTicks.IsTickInterval(60))
            return false;

        lock (PendingClosures)
            PendingClosures.Add(interior);
        return false;
    }

    private static void ProcessClosures()
    {
        Map[] pending;
        lock (PendingClosures)
        {
            if (PendingClosures.Count == 0)
                return;
            pending = PendingClosures.ToArray();
            PendingClosures.Clear();
        }
        if (!Bridge.Active || !Bridge.Host)
            return;

        foreach (Map interior in pending)
        {
            if (interior.Disposed || !Find.Maps.Contains(interior))
                continue;
            try
            {
                Evacuate(interior);
            }
            catch (Exception error)
            {
                Log.ErrorOnce($"Vehicle interior evacuation deferred: {error}", interior.uniqueID ^ 174133351);
            }
        }
    }

    private static void Evacuate(Map interior)
    {
        Pawn vehicle = Bridge.Vehicle(interior);
        int vehicleColony = VehicleOwner(vehicle, interior);
        List<Pawn> occupants = interior.mapPawns.AllPawns.Where(pawn => !pawn.Dead).ToList();
        if (occupants.Count > 0)
        {
            foreach (Pawn occupant in occupants)
            {
                Map destination = Destination(occupant.Faction, vehicle?.Faction, vehicleColony, vehicle?.MapHeld);
                if (destination == null || !TryCell(destination, out IntVec3 cell))
                    continue;

                MoveOccupant(occupant, cell, destination);
                break;
            }
            return;
        }

        Thing cargo = interior.listerThings.AllThings.FirstOrDefault(IsCargo);
        if (cargo != null)
        {
            Map destination = Destination(null, vehicle?.Faction, vehicleColony, vehicle?.MapHeld);
            if (destination != null && TryCell(destination, out IntVec3 cell))
            {
                using var scope = Multiplayer.ColonyScope(destination.ParentFaction);
                SkipUtility.SkipTo(cargo, cell, destination);
            }
            return;
        }

        PocketMapUtility.DestroyPocketMap(interior);
    }

    private static bool IsCargo(Thing thing) => thing.def.category == ThingCategory.Item;

    private static void MoveOccupant(Pawn pawn, IntVec3 cell, Map destination)
    {
        Map origin = pawn.Map;
        IntVec3 originCell = pawn.Position;
        ThingOwner holder = pawn.holdingOwner;
        if (holder != null && !holder.Remove(pawn))
            return;

        try
        {
            using var scope = Multiplayer.ColonyScope(destination.ParentFaction);
            SkipUtility.SkipTo(pawn, cell, destination);
        }
        finally
        {
            if (!pawn.Spawned && !pawn.Destroyed && pawn.holdingOwner == null)
            {
                if (holder != null)
                    holder.TryAdd(pawn, false);
                else if (origin != null)
                    GenSpawn.Spawn(pawn, originCell, origin);
            }
        }
    }

    private static Map Destination(Faction pawnFaction, Faction vehicleFaction, int vehicleColony, Map nearby)
    {
        int pawnColony = Bridge.Colony(pawnFaction);
        Faction sharedFaction = pawnFaction?.def?.isPlayer == true ? pawnFaction : vehicleFaction;
        bool Permitted(Map map)
        {
            if (map == null || map.Disposed || map.IsPocketMap || !Find.Maps.Contains(map))
                return false;
            if (pawnColony > 0 || vehicleColony > 0)
            {
                int target = Bridge.Colony(map.ParentFaction);
                return (pawnColony > 0 || pawnFaction?.def?.isPlayer != true)
                    && CanEvacuate(pawnColony, vehicleColony, target)
                    && Bridge.MapAllowed(map, map.ParentFaction, target);
            }
            return sharedFaction?.def?.isPlayer == true && map.ParentFaction == sharedFaction
                && Bridge.MapAllowed(map, sharedFaction, 0);
        }

        if (Permitted(nearby))
            return nearby;

        return Find.Maps.FirstOrDefault(map => Permitted(map) && map.Parent is RimWorld.Planet.Settlement);
    }

    private static bool TryCell(Map destination, out IntVec3 cell)
    {
        return CellFinder.TryFindRandomCellNear(destination.Center, destination, 30,
            position => position.InBounds(destination) && position.Standable(destination) && !position.Fogged(destination)
                && position.GetFirstPawn(destination) == null,
            out cell);
    }
}
