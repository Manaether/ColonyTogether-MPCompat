using System.Linq;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

public sealed partial class CargoBox
{
    private static string collectAction;

    private static void InstallCollect()
    {
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(CargoBox), nameof(RequestCollect)),
            "cargo box floor collection button");
        collectAction = Multiplayer.RegisterAction(typeof(CargoBox), nameof(CollectFloor), 1, ActionPolicy.None);
        Bridge.Require(collectAction, "cargo box floor collection");
    }

    private static bool CanCollect(Pawn vehicle) => vehicle.Spawned && Retrofit.Stationary(vehicle);

    private Command_Action CollectCommand(Pawn vehicle)
    {
        var command = new Command_Action
        {
            defaultLabel = Text("Collect floor items", "Ranger les objets"),
            defaultDesc = Text(
                "Move loose stacks from this cabin into the box and allow their item types in Storage. Stored, forbidden and reserved stacks stay in place. Each stack must fit in full.",
                "Range les piles entières au sol dans le coffre et autorise leurs types dans le stockage. Les piles stockées, interdites, réservées ou trop grandes restent en place."),
            icon = def.uiIcon,
            groupable = false,
            action = RequestCollect
        };
        if (!CanCollect(vehicle))
            command.Disable(Text("Stop and undraft the vehicle. Finish caravan packing first.",
                "Arrêtez et démobilisez le véhicule. Terminez les préparatifs de la caravane."));
        return command;
    }

    private void RequestCollect()
    {
        if (!Startup.Ready || !Bridge.Active || LiveVehicle() is not { } vehicle ||
            vehicle.Faction != Faction.OfPlayer || !CanCollect(vehicle))
            return;

        var game = Current.Game;
        Multiplayer.RequestAction(collectAction, 1, new object[] { Map.uniqueID, thingIDNumber },
            (status, result, _) =>
            {
                if (game != Current.Game || status == ActionStatus.Pending) return;
                int moved = status == ActionStatus.Completed && result is int count ? count : -1;
                string message = moved switch
                {
                    -2 => Text("The vehicle is over its cargo capacity.", "Le véhicule dépasse sa capacité de chargement."),
                    < 0 => Text("Floor loading could not be confirmed. Check vehicle, map and permissions.",
                        "Chargement du sol non confirmé. Vérifiez le véhicule, la carte et les droits."),
                    0 => Text("No loose cabin stacks could be loaded.", "Aucune pile au sol dans la cabine n’a pu être chargée."),
                    1 => Text("Loaded 1 cabin floor stack.", "1 pile au sol dans la cabine a été chargée."),
                    _ => Text($"Loaded {moved} cabin floor stacks.", $"{moved} piles au sol dans la cabine ont été chargées.")
                };
                Messages.Message(message, moved > 0 ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput,
                    historical: false);
            });
    }

    internal static bool LooseFloorCell(IntVec3 cell, IntVec3 boxCell, SlotGroup group, Zone zone) =>
        cell != boxCell && group == null && zone is not Zone_Stockpile;

    private bool Collectible(Thing stack)
    {
        if (!Staged(stack) || !stack.def.EverHaulable || !GetParentStoreSettings().AllowedToAccept(stack))
            return false;
        var cell = stack.Position;
        return cell.InBounds(Map) && !cell.OnEdge(Map) && cell.Standable(Map) &&
            LooseFloorCell(cell, Position, Map.haulDestinationManager.SlotGroupAt(cell), Map.zoneManager.ZoneAt(cell));
    }

    internal static int CollectFloor(int mapId, int boxId)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            MapGenerator.mapBeingGenerated != null || LongEventHandler.AnyEventNowOrWaiting)
            return -1;

        var map = Find.Maps.SingleOrDefault(candidate => candidate.uniqueID == mapId && candidate.IsPocketMap && !candidate.Disposed);
        var boxes = Boxes(map).Take(2).ToArray();
        int sender = Multiplayer.CurrentPlayer;
        if (boxes.Length != 1 || boxes[0] is not { } box || box.thingIDNumber != boxId ||
            box.LiveVehicle() is not { Spawned: true } vehicle || box.Faction != vehicle.Faction ||
            !Bridge.Authorized(sender, vehicle, out int colony) ||
            !Bridge.MapAllowed(vehicle.Map, vehicle.Faction, colony))
            return -1;

        using var scope = Multiplayer.ColonyScope(vehicle.Faction);
        if (Faction.OfPlayer != vehicle.Faction || !CanCollect(vehicle)) return -1;
        if (!CanDeposit(Payload.Used(vehicle), Payload.Capacity(vehicle))) return -2;

        int moved = 0;
        // Re-register the same stack objects in the shelf. Moving cabin stacks does not add payload mass.
        var candidates = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
            .OrderBy(stack => stack.thingIDNumber).ToArray();
        foreach (var stack in candidates)
        {
            if (!box.Collectible(stack) || !CanMove(sender, colony, stack) ||
                StackGap.Fits(box, stack) < stack.stackCount)
                continue;
            box.Enable(stack.def);
            if (box.SettingsAllow(stack) && MoveStack(stack, box.Position, vehicle, box))
                moved++;
        }
        return moved;
    }
}
