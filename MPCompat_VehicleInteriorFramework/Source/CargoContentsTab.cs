using System;
using System.Linq;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

public sealed class CargoContentsTab : ITab
{
    private Vector2 scroll;
    private int selected, editing, expected;
    private string buffer;

    public CargoContentsTab()
    {
        size = new Vector2(480f, 450f);
        labelKey = "TabTransporterContents";
    }

    public override bool IsVisible => CargoStorageTab.Shelf(SelObject as Thing) != null;

    protected override void FillTab()
    {
        if (SelObject is not Pawn vehicle || CargoStorageTab.Shelf(vehicle) is not { } box) return;
        if (selected != vehicle.thingIDNumber)
        {
            selected = vehicle.thingIDNumber;
            scroll = default;
            editing = 0;
        }
        var request = new CargoUnload(vehicle, box);
        var items = CargoUnload.Goods(vehicle, box.Map).OrderBy(t => t.def.label).ThenBy(t => t.thingIDNumber).ToArray();
        float used = Payload.Used(vehicle), capacity = Payload.Capacity(vehicle);
        bool parked = CargoUnload.Parked(vehicle);
        float width = size.x - 24f;
        Widgets.Label(new Rect(12, 10, width - 146, 28), Text($"Load   {used:0.##} / {capacity:0.##} kg",
            $"Charge   {used:0.##} / {capacity:0.##} kg"));
        if (parked && items.Length > 0 && Widgets.ButtonText(new Rect(width - 125, 8, 137, 30), CargoUnload.All))
            request.Confirm();

        string notice = !parked ? CargoUnload.ParkHint : used > capacity ?
            Text($"Overloaded by {used-capacity:0.##} kg. Drop cargo outside.",
                $"Surcharge de {used-capacity:0.##} kg. Déchargez à l’extérieur.") :
            Text("Shelf, floor and vehicle cargo. Dropped goods are forbidden.",
                "Coffre, sol et soute. Les objets déposés seront interdits.");
        Widgets.Label(new Rect(12, 43, width, 47), notice);
        if (items.Length == 0)
        {
            Widgets.Label(new Rect(12, 95, width, 48), Text("No cargo to drop. Personal inventories stay with pawns.",
                "Rien à décharger. Les inventaires personnels restent sur les colons."));
            return;
        }
        var view = new Rect(0, 0, width - 18, items.Length * 38f);
        Widgets.BeginScrollView(new Rect(12, 92, width, size.y - 104), ref scroll, view);
        try
        {
            for (int i = 0; i < items.Length; i++)
            {
                float y = i * 38f;
                if (y + 38f < scroll.y || y > scroll.y + size.y) continue;
                Thing item = items[i];
                int count = item.stackCount;
                bool changed = editing == item.thingIDNumber && expected != count;
                var row = new Rect(0, y, view.width, 36);
                if (i % 2 == 0) Widgets.DrawLightHighlight(row);
                Widgets.ThingIcon(new Rect(2, y + 3, 30, 30), item);
                string name = item.LabelCap;
                var label = new Rect(38, y + 5, view.width - 218, 26);
                Widgets.Label(label, name.Truncate(label.width));
                TooltipHandler.TipRegion(label, name + "   " + (item.GetStatValue(StatDefOf.Mass) * count).ToString("0.##") + " kg");
                if (!parked) continue;
                var number = new Rect(view.width - 174, y + 3, 72, 30);
                if (changed)
                {
                    if (Widgets.ButtonText(new Rect(number.x, number.y, 168, 30), Text("Changed – refresh", "Modifié – actualiser")))
                        editing = 0;
                    continue;
                }
                if (editing == item.thingIDNumber)
                    buffer = Widgets.TextField(number, buffer, 10);
                else if (Widgets.ButtonText(number, count.ToString()))
                {
                    editing = item.thingIDNumber;
                    expected = count;
                    buffer = count.ToString();
                }
                if (Widgets.ButtonText(new Rect(view.width - 96, y + 3, 94, 30), Text("Drop", "Déposer")))
                {
                    int take = count;
                    if ((editing != item.thingIDNumber || int.TryParse(buffer, out take)) && take > 0 && take <= count)
                    {
                        request.Send(new[] { item.thingIDNumber, count, take });
                        editing = 0;
                    }
                    else Messages.Message(Text("Enter a quantity within the stack size.",
                        "Saisissez une quantité comprise dans la pile."), MessageTypeDefOf.RejectInput, historical:false);
                }
            }
        }
        finally { Widgets.EndScrollView(); }
    }
}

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
