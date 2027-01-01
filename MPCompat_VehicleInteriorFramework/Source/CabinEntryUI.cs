using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

internal sealed partial class CabinEntry
{
    private readonly Pawn vehicle;
    private readonly CabinAccess access;
    private readonly Game game = Current.Game;

    internal CabinEntry(Pawn vehicle, CabinAccess access)
    {
        this.vehicle = vehicle;
        this.access = access;
    }

    private static string Title => Text("Cabin access", "Accès à la cabine");
    private static string Status(int n) => n == 0 ? Text("Open to everyone", "Ouvert à tous") :
        Text($"Assigned only ({n})", $"Accès réservé ({n})");

    internal Command_Action Command() => new()
    {
        defaultLabel = Title,
        defaultDesc = Status(access.Assigned.Count) + "\n\n" + Text(
            "Choose who may enter the cabin on foot, including for work and hauling. Clear the list to reopen it.",
            "Choisissez qui peut entrer à pied dans la cabine, y compris pour travailler et transporter. Videz la liste pour rouvrir l’accès."),
        icon = access.Assigned.Count == 0 ? TexCommand.ForbidOff : TexCommand.ForbidOn,
        groupable = false,
        action = Edit
    };

    private bool CurrentLink() => game == Current.Game && Bridge.Active && vehicle.Spawned &&
        vehicle.Faction == Faction.OfPlayer && For(vehicle, Bridge.Interior(vehicle)) == access;

    private void Edit()
    {
        if (CurrentLink()) Find.WindowStack.Add(new Editor(this));
    }

    private sealed class Editor : Window
    {
        private readonly CabinEntry owner;
        private readonly int revision;
        private readonly HashSet<int> selected;
        private readonly List<(int id, string name)> rows;
        private Vector2 scroll;
        private bool sent;

        internal Editor(CabinEntry owner)
        {
            this.owner = owner;
            revision = owner.access.Revision;
            selected = owner.access.Assigned.ToHashSet();
            rows = Candidates(owner.vehicle, owner.access.map)
                .GroupBy(p => p.LabelShortCap.ToString())
                .SelectMany(group => group.Select(p => (id: p.thingIDNumber,
                    name: group.Count() > 1 ? $"{group.Key} (#{p.thingIDNumber})" : group.Key)))
                .OrderByDescending(row => selected.Contains(row.id)).ThenBy(row => row.name).ThenBy(row => row.id).ToList();
            foreach (int id in selected.Except(rows.Select(row => row.id)).OrderBy(id => id).ToArray())
                rows.Add((id, Text($"Away or unavailable (#{id})", $"Absent ou indisponible (n° {id})")));
            doCloseX = true;
            closeOnCancel = true;
            forcePause = false;
            absorbInputAroundWindow = true;
        }

        public override Vector2 InitialSize => new(470, 560);

        public override void DoWindowContents(Rect rect)
        {
            if (!owner.CurrentLink() || revision != owner.access.Revision)
            {
                Close();
                Messages.Message(Changed, MessageTypeDefOf.RejectInput, historical:false);
                return;
            }
            float w = rect.width;
            Widgets.Label(new Rect(0, 0, w - 24, 28), (Title + " — " + owner.vehicle.LabelCap).Truncate(w - 24));
            Widgets.Label(new Rect(0, 32, w - 144, 30), Status(selected.Count));
            if (Widgets.ButtonText(new Rect(w - 142, 28, 142, 30), Text("Clear list", "Vider la liste")))
                selected.Clear();
            Widgets.Label(new Rect(0, 68, w, 62), Text(
                "An empty list allows everyone. Entry includes work, hauling and stepping inside from a seat. Exits and normal boarding stay open.",
                "Une liste vide autorise tout le monde. L’accès inclut le travail, le transport et l’entrée depuis un siège. La sortie et l’embarquement restent libres."));
            var outer = new Rect(0, 133, w, rect.height - 185);
            var view = new Rect(0, 0, w - 20, rows.Count * 32f);
            Widgets.BeginScrollView(outer, ref scroll, view);
            try
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    float y = i * 32f;
                    if (y + 32 < scroll.y || y > scroll.y + outer.height) continue;
                    var row = rows[i];
                    var line = new Rect(0, y, view.width, 30);
                    if (i % 2 == 0) Widgets.DrawLightHighlight(line);
                    bool on = selected.Contains(row.id);
                    Widgets.CheckboxLabeled(line, row.name.Truncate(line.width - 40), ref on);
                    if (on) selected.Add(row.id);
                    else selected.Remove(row.id);
                }
            }
            finally { Widgets.EndScrollView(); }

            if (Widgets.ButtonText(new Rect(0, rect.height - 36, 132, 36), "Cancel".Translate())) Close();
            if (Widgets.ButtonText(new Rect(w - 168, rect.height - 36, 168, 36), Text("Apply", "Appliquer")))
                Apply();
        }

        private static string Changed => Text("Cabin access changed or could not be saved. Reopen Cabin access.",
            "Accès modifié ou enregistrement impossible. Rouvrez l’accès à la cabine.");

        private void Apply()
        {
            if (sent || !owner.CurrentLink()) return;
            sent = true;
            Close();
            Multiplayer.RequestAction(action, 1, new object[] { owner.vehicle.thingIDNumber, owner.access.map.uniqueID,
                revision, selected.OrderBy(id => id).ToArray() }, (status, result, reason) =>
            {
                if (owner.game != Current.Game || status == ActionStatus.Pending) return;
                if (status != ActionStatus.Completed || result is not true)
                    Messages.Message(Changed, MessageTypeDefOf.RejectInput, historical:false);
                else
                    Messages.Message(Title + " — " + Status(selected.Count), MessageTypeDefOf.TaskCompletion, historical:false);
            });
        }
    }
}
