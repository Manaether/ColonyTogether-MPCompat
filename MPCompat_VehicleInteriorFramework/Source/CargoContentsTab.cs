using System;
using System.Linq;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

internal sealed partial class CargoUnload
{
    internal static string All => Text("Unload all", "Tout décharger");
    internal static string ParkHint => Text("Stop and undraft the vehicle. Finish loading or packing first.",
        "Arrêtez et démobilisez le véhicule. Terminez le chargement ou les préparatifs.");
    private readonly Game game = Current.Game;
    private readonly Pawn vehicle;
    private readonly CargoBox box;
    private readonly int outsideId, mapId;
    private bool sent;

    internal CargoUnload(Pawn vehicle, CargoBox box)
    {
        this.vehicle = vehicle;
        this.box = box;
        outsideId = vehicle.Map.uniqueID;
        mapId = box.Map.uniqueID;
    }

    internal Command_Action Command()
    {
        var command = new Command_Action
        {
            defaultLabel = All,
            defaultDesc = Text("Drop cargo outside this vehicle. Leave passengers and personal inventories aboard.",
                "Déposez le chargement à l’extérieur. Les passagers et leurs inventaires restent à bord."),
            icon = box.def.uiIcon,
            action = Confirm,
            groupable = false
        };
        if (!Parked(vehicle)) command.Disable(ParkHint);
        return command;
    }

    private sealed class Prompt : Dialog_MessageBox
    {
        internal Prompt(string text, Action accept) : base(text, All, accept, "Cancel".Translate())
        {
            forcePause = false;
            closeOnCancel = true;
        }
    }

    private bool CurrentSelection() => !sent && game == Current.Game && Bridge.Active && vehicle.Spawned &&
        vehicle.Map.uniqueID == outsideId && box.Spawned && box.Map.uniqueID == mapId &&
        CargoStorageTab.Shelf(vehicle) == box && Parked(vehicle);

    internal void Confirm()
    {
        if (!CurrentSelection()) return;
        var rows = Goods(vehicle, box.Map).Take(MaxStacks).SelectMany(t => new[] { t.thingIDNumber, t.stackCount, t.stackCount }).ToArray();
        if (rows.Length == 0)
        {
            Messages.Message(Text("No cargo to unload.", "Aucun chargement à décharger."), MessageTypeDefOf.RejectInput, historical:false);
            return;
        }
        int count = rows.Length / 3;
        Find.WindowStack.Add(new Prompt(Text(
            $"Unload {count} stacks from {vehicle.LabelCap} onto clear ground outside? This includes the cabin floor. Dropped goods will be forbidden to prevent reloading. Pawns keep their inventories.",
            $"Décharger {count} piles de {vehicle.LabelCap} sur le sol libre à l’extérieur, y compris les objets au sol dans la cabine ? Ils seront interdits pour éviter leur rechargement. Les colons gardent leurs inventaires."),
            () => Send(rows)));
    }

    internal void Send(int[] rows)
    {
        if (!CurrentSelection() || !ValidRequest(rows)) return;
        sent = true;
        Multiplayer.RequestAction(action, 1, new object[] { outsideId, mapId, vehicle.thingIDNumber, box.thingIDNumber, rows },
            (status, result, reason) =>
            {
                if (game != Current.Game || status == ActionStatus.Pending) return;
                int total = rows.Length / 3;
                int done = status == ActionStatus.Completed && result is int n ? n : -1;
                if (done == total)
                    Messages.Message(Text($"Unloaded {done} stacks outside. Allow them when ready to haul.",
                        $"{done} piles déchargées. Autorisez-les pour les transporter."), MessageTypeDefOf.TaskCompletion, historical:false);
                else
                    Messages.Message(done < 0 ? Text("Unload not confirmed. Check vehicle, map and permissions.",
                        "Déchargement non confirmé. Vérifiez le véhicule, la carte et les droits.") :
                        Text($"Unloaded {done}/{total} stacks. Check free space, reservations and ownership.",
                            $"{done}/{total} piles déchargées. Vérifiez la place, les réservations et les droits."),
                        MessageTypeDefOf.RejectInput, historical:false);
            });
    }
}
