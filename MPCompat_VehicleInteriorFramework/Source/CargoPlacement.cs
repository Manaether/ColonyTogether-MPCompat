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

// VIF calls the cab door RemoteSeat. Its command picks a local cell. Only the host moves the box.
internal sealed class CargoPlacement
{
    private static readonly Type Seat = Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building");
    internal static readonly MethodInfo Gizmos = AccessTools.DeclaredMethod(Seat, "GetGizmos");
    private static readonly PropertyInfo Linked = AccessTools.Property(Seat, "LinkedVehicle");
    private static string action;
    private readonly Game game = Current.Game;
    private readonly Map map;
    private readonly int seatId, vehicleId, boxId, oldX, oldZ;

    private CargoPlacement(Thing seat, Pawn vehicle, CargoBox box)
    {
        map = seat.Map;
        seatId = seat.thingIDNumber;
        vehicleId = vehicle.thingIDNumber;
        boxId = box?.thingIDNumber ?? 0;
        oldX = box?.Position.x ?? -1;
        oldZ = box?.Position.z ?? -1;
    }

    internal static void Install(Harmony h)
    {
        if (Gizmos == null || Linked == null) throw new MissingMemberException("Vehicle cab access");
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(CargoPlacement), nameof(Choose)), "cargo placement target");
        action = Multiplayer.RegisterAction(typeof(CargoPlacement), nameof(PositionCargoBox), 1, ActionPolicy.None);
        Bridge.Require(action, "place or move cargo box");
        h.Patch(Gizmos, postfix: new HarmonyMethod(typeof(CargoPlacement), nameof(Append)));
    }

    private static bool LinkedSeat(Thing seat, Pawn vehicle) =>
        seat.Spawned && Seat.IsInstanceOfType(seat) && seat.Faction == vehicle.Faction &&
        Linked.GetValue(seat) == vehicle && Bridge.Interior(vehicle) == seat.Map;

    private static IEnumerable<Gizmo> Append(IEnumerable<Gizmo> __result, Thing __instance)
    {
        foreach (var gizmo in __result) yield return gizmo;
        if (!Startup.Ready || !Bridge.Active || !__instance.Spawned ||
            Bridge.Vehicle(__instance.Map) is not { } vehicle || vehicle.Faction != Faction.OfPlayer ||
            !LinkedSeat(__instance, vehicle) || !Hull.HasInterior(vehicle) || !Open(vehicle, __instance.Map)) yield break;
        var boxes = Boxes(__instance.Map).Take(2).ToArray();
        if (boxes.Length > 1) yield break;
        var command = new Command_Action
        {
            defaultLabel = boxes.Length == 0 ? Text("Place cargo box", "Placer un coffre") :
                Text("Move cargo box", "Déplacer le coffre"),
            defaultDesc = Text("Choose an empty floor tile with space beside it. Cargo stays in the vehicle.",
                "Choisissez une case libre avec une case voisine dégagée. Le chargement reste dans le véhicule."),
            icon = TexCommand.Install,
            action = new CargoPlacement(__instance, vehicle, boxes.FirstOrDefault()).Choose
        };
        if (!vehicle.Spawned || !Retrofit.Stationary(vehicle))
            command.Disable(Text("Park, undraft and finish caravan packing first.",
                "Stationnez le véhicule, démobilisez-le et terminez le chargement de la caravane."));
        yield return command;
    }

    internal static bool Matches(int expectedId, int x, int z, int actualId, IntVec3 origin) =>
        expectedId == actualId && (expectedId == 0 ? x == -1 && z == -1 :
            expectedId > 0 && x == origin.x && z == origin.z);

    internal static bool Inside(int x, int z, int width, int height) =>
        x > 0 && z > 0 && x < width - 1 && z < height - 1;

    private static bool Valid(Map map, IntVec3 cell, CargoBox box)
    {
        if (!Inside(cell.x, cell.z, map.Size.x, map.Size.z) || !CanPlace(map, cell) ||
            map.reservationManager.IsReserved(cell) || map.physicalInteractionReservationManager.IsReserved(cell))
            return false;
        foreach (var dir in GenAdj.CardinalDirections)
        {
            var next = cell + dir;
            if (CanPlace(map, next) || (box != null && next == box.Position &&
                !next.GetThingList(map).Any(t => t != box && (t is Building or Pawn || t.def.category == ThingCategory.Item))))
                return true;
        }
        return false;
    }

    private bool CurrentMap => game == Current.Game && Bridge.Active && !map.Disposed && Find.CurrentMap == map;

    private void Choose()
    {
        if (!CurrentMap) return;
        var target = TargetingParameters.ForCell();
        target.validator = t => CurrentMap && t.Map == map && Valid(map, t.Cell, Boxes(map).FirstOrDefault());
        Find.Targeter.BeginTargeting(target, Submit);
    }

    private void Submit(LocalTargetInfo target)
    {
        if (!CurrentMap || !target.IsValid || target.HasThing) return;
        Multiplayer.RequestAction(action, 1, new object[] { map.uniqueID, seatId, vehicleId, boxId,
            oldX, oldZ, target.Cell.x, target.Cell.z }, (status, result, reason) =>
        {
            if (game != Current.Game || status == ActionStatus.Pending) return;
            if (status != ActionStatus.Completed || result is not true)
                Messages.Message(Text("Cargo box placement unconfirmed. Check the vehicle and choose a clear tile.",
                    "Placement du coffre non confirmé. Vérifiez le véhicule et choisissez une case libre."),
                    MessageTypeDefOf.RejectInput, historical: false);
        });
    }

    internal static bool PositionCargoBox(int mapId, int seatId, int vehicleId, int boxId, int oldX, int oldZ, int x, int z)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            MapGenerator.mapBeingGenerated != null || LongEventHandler.AnyEventNowOrWaiting) return false;
        var map = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && m.IsPocketMap && !m.Disposed);
        if (map == null || Bridge.Vehicle(map) is not { Spawned: true } vehicle ||
            vehicle.thingIDNumber != vehicleId || !Hull.HasInterior(vehicle) || !Open(vehicle, map) ||
            !Bridge.Authorized(Multiplayer.CurrentPlayer, vehicle, out int colony) ||
            !Bridge.MapAllowed(vehicle.Map, vehicle.Faction, colony)) return false;
        using var scope = Multiplayer.ColonyScope(vehicle.Faction);
        if (vehicle.Faction != Faction.OfPlayer || !Retrofit.Stationary(vehicle) ||
            !map.listerThings.AllThings.Any(t => t.thingIDNumber == seatId && LinkedSeat(t, vehicle))) return false;

        var boxes = Boxes(map).Take(2).ToArray();
        var box = boxes.FirstOrDefault();
        var cell = new IntVec3(x, 0, z);
        if (boxes.Length > 1 || !Matches(boxId, oldX, oldZ, box?.thingIDNumber ?? 0, box?.Position ?? IntVec3.Invalid) ||
            !Valid(map, cell, box)) return false;
        if (box == null)
        {
            Place(vehicle, map, cell);
            return Present(map);
        }
        if (box.Faction != vehicle.Faction || map.reservationManager.IsReserved(box) ||
            map.physicalInteractionReservationManager.IsReserved(box)) return false;
        if (map.reservationManager.IsReserved(box.Position) ||
            map.physicalInteractionReservationManager.IsReserved(box.Position)) return false;
        var contents = box.Position.GetThingList(map).Where(t => t.def.category == ThingCategory.Item).ToArray();
        if (contents.Any(t => t.holdingOwner != map.spawnedThings || t.stackCount > t.def.stackLimit ||
            t.Faction != null && t.Faction != vehicle.Faction ||
            t.def.size.Area != 1 || map.reservationManager.IsReserved(t) ||
            map.physicalInteractionReservationManager.IsReserved(t) ||
            !CanMove(Multiplayer.CurrentPlayer, colony, t))) return false;
        var origin = box.Position;
        try
        {
            Relocate(box, cell);
            foreach (var stack in contents) Relocate(stack, cell);
        }
        catch
        {
            if (box.Spawned && box.Position != origin) Relocate(box, origin);
            foreach (var stack in contents)
                if (stack.Spawned && stack.Position != origin) Relocate(stack, origin);
            throw;
        }
        finally { MarkDirty(contents.Concat(new Thing[] { vehicle, box }).ToArray()); }
        return true;
    }
}
