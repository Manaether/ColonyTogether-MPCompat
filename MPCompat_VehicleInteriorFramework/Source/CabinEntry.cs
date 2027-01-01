using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

// CT replicates saved map components. Keep the list on the persistent pocket map,
// independent of the current driver, exterior map, cargo fixture and player slot.
public sealed class CabinAccess : MapComponent
{
    internal const int Limit = 2048;
    private List<int> assigned = new();
    private int revision;
    internal int Revision => revision;
    internal IReadOnlyList<int> Assigned => assigned;

    public CabinAccess(Map map) : base(map) { }

    public override void MapComponentTick() => CabinConstruction.Observe(map);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref revision, "entryRevision", 0);
        Scribe_Collections.Look(ref assigned, "assignedPawnIds", LookMode.Value);
        assigned ??= new List<int>();
        if (Scribe.mode == LoadSaveMode.LoadingVars) assigned.Sort();
    }

    internal bool Admits(int pawnId) => assigned.Count == 0 || assigned.BinarySearch(pawnId) >= 0;

    // An absent assignment can be kept or removed, never added by guessing a pawn ID.
    internal bool Replace(int expected, int[] ids, HashSet<int> available)
    {
        if (expected != revision || ids == null || ids.Length > Limit || available == null) return false;
        var next = new HashSet<int>();
        foreach (int id in ids)
            if (id <= 0 || !next.Add(id) || (!available.Contains(id) && assigned.BinarySearch(id) < 0))
                return false;
        assigned = next.OrderBy(id => id).ToList();
        revision++;
        return true;
    }
}

internal sealed partial class CabinEntry
{
    private static readonly Type Vehicle = Bridge.Vf("Vehicles.VehiclePawn");
    private static readonly PropertyInfo Aboard = AccessTools.Property(Vehicle, "AllPawnsAboard");
    private static AccessTools.FieldRef<object, Thing> departure;
    private static Action invalidate;
    private static string action;

    internal static void Install(Harmony h)
    {
        Type graph = Bridge.Vif("VehicleInteriorFramework.ConnectedMaps.InteriorGraph");
        Type edge = Bridge.Vif("VehicleInteriorFramework.ConnectedMaps.Connection");
        Type portal = Bridge.Vif("SimplePortalLib.CompSimplePortal");
        Type utility = Bridge.Vif("SimplePortalLib.LoaderToil.EnterSimplePortalUtility");
        Type haul = Bridge.Vif("SimplePortalLib.LoaderToil.JobDriver_HaulToSimplePortal");
        if (Aboard == null) throw new MissingMemberException("Vehicle occupants");
        departure = AccessTools.FieldRefAccess<Thing>(edge, "departure");
        invalidate = AccessTools.DeclaredMethod(graph, "Invalidate", Type.EmptyTypes).CreateDelegate<Action>();
        void Patch(Type type, string method, string prefix, params Type[] parameters)
        {
            MethodInfo target = AccessTools.DeclaredMethod(type, method, parameters)
                ?? throw new MissingMethodException(type.FullName, method);
            h.Patch(target, prefix: new HarmonyMethod(typeof(CabinEntry), prefix));
        }
        Patch(graph, "Landing", nameof(Landing), edge, typeof(Pawn), typeof(IntVec3).MakeByRefType(), typeof(bool));
        Patch(utility, "CanEnterPortal", nameof(Manual), typeof(Pawn), portal);
        Patch(utility, "HasJobOnPortal", nameof(HaulJob), typeof(Pawn), portal, typeof(Thing));
        Patch(haul, "TryAdd", nameof(Deliver), portal, typeof(Thing), typeof(bool));
        Patch(Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building"), "UnloadPawn", nameof(IntoCabin),
            Vehicle, Bridge.Vf("Vehicles.VehicleRoleHandler"), typeof(Pawn), typeof(bool));
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(CabinEntry), nameof(Edit)), "cabin access editor");
        Bridge.Require(Multiplayer.RegisterWindowRule(typeof(Editor), "local"), "cabin access window");
        action = Multiplayer.RegisterAction(typeof(CabinEntry), nameof(SetCabinAccess), 1, ActionPolicy.CancelNullArguments);
        Bridge.Require(action, "cabin access assignments");
    }

    internal static CabinAccess For(Pawn pawn, Map cabin) =>
        cabin != null && !cabin.Disposed && cabin.IsPocketMap && Bridge.Vehicle(cabin) == pawn &&
        Open(pawn, cabin) ? cabin.GetComponent<CabinAccess>() : null;

    // VIF's incoming edge starts at the vehicle pawn. Outgoing edges start at
    // the portal building. Manual entry also sets evacuation=true, so use direction.
    internal static bool Allowed(Thing source, Pawn pawn)
    {
        if (pawn == null || source is not Pawn vehicle || !Vehicle.IsInstanceOfType(vehicle) ||
            Bridge.Interior(vehicle)?.GetComponent<CabinAccess>() is not { } access ||
            access.Assigned.Count == 0 || !Bridge.Active) return true;
        bool Listed(Pawn p) => p.Faction == vehicle.Faction && access.Admits(p.thingIDNumber);
        return Listed(pawn) && (pawn.carryTracker?.CarriedThing is not Pawn carried || Listed(carried));
    }

    private static bool Landing(object __0, Pawn __1, ref IntVec3 __2, ref bool __result)
    {
        if (Allowed(departure(__0), __1)) return true;
        __2 = IntVec3.Invalid;
        __result = false;
        return false;
    }

    private static bool Manual(Pawn __0, ThingComp __1, ref AcceptanceReport __result)
    {
        if (Allowed(__1?.parent, __0)) return true;
        __result = Text("Cabin access restricted", "Accès à la cabine restreint");
        return false;
    }

    // VIF can drop a seated pawn directly onto the interior floor, including
    // during a seat swap. Ordinary VF boarding and outdoor disembarking do not use this.
    private static bool IntoCabin(Pawn __0, Pawn __2, ref bool __result)
    {
        if (Allowed(__0, __2)) return true;
        __result = false;
        return false;
    }

    // Some loader jobs transfer a carried pawn directly instead of crossing an edge.
    // Delivering ordinary items to the portal does not put the hauler inside.
    private static bool HaulJob(ThingComp __1, Thing __2, ref bool __result) =>
        Deliver(__1, __2, ref __result);

    private static bool Deliver(ThingComp __0, Thing __1, ref bool __result)
    {
        if (__1 is not Pawn pawn || Allowed(__0?.parent, pawn)) return true;
        __result = false;
        return false;
    }

    private static IEnumerable<Pawn> Candidates(Pawn vehicle, Map cabin) =>
        vehicle.Map.mapPawns.AllPawnsSpawned.Concat(cabin.mapPawns.AllPawnsSpawned)
            .Concat((IEnumerable<Pawn>)Aboard.GetValue(vehicle))
            .Where(p => p != null && !p.Dead && !p.Destroyed && p.Faction == vehicle.Faction &&
                p.thingIDNumber > 0 && !Vehicle.IsInstanceOfType(p))
            .Distinct();

    internal static bool SetCabinAccess(int vehicleId, int mapId, int expected, int[] ids)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            MapGenerator.mapBeingGenerated != null || LongEventHandler.AnyEventNowOrWaiting ||
            ids == null || ids.Length > CabinAccess.Limit) return false;
        var cabin = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && !m.Disposed && m.IsPocketMap);
        if (Bridge.Vehicle(cabin) is not { Spawned: true } vehicle || vehicle.thingIDNumber != vehicleId ||
            !Vehicle.IsInstanceOfType(vehicle) || Bridge.Interior(vehicle) != cabin ||
            !Bridge.Authorized(Multiplayer.CurrentPlayer, vehicle, out int colony) ||
            !Bridge.MapAllowed(vehicle.Map, vehicle.Faction, colony)) return false;
        using var scope = Multiplayer.ColonyScope(vehicle.Faction);
        if (vehicle.Faction != Faction.OfPlayer || For(vehicle, cabin) is not { } access ||
            !access.Replace(expected, ids, Candidates(vehicle, cabin).Select(p => p.thingIDNumber).ToHashSet()))
            return false;
        invalidate();
        return true;
    }
}
