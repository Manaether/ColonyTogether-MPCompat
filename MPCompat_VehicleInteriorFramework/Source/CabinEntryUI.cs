using System;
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
        private readonly CabinRoster roster;
        private readonly CabinWidgets ui = CabinWidgets.Create();
        private string query = "";
        private Vector2 scroll;
        private bool sent;

        internal Editor(CabinEntry owner)
        {
            this.owner = owner;
            revision = owner.access.Revision;
            var rows = Candidates(owner.vehicle, owner.access.map)
                .GroupBy(p => p.LabelShortCap.ToString())
                .SelectMany(group => group.Select(p => new CabinRow(p.thingIDNumber,
                    group.Count() > 1 ? $"{group.Key} (#{p.thingIDNumber})" : group.Key, CabinRow.Classify(p), p)));
            roster = new CabinRoster(rows, owner.access.Assigned);
            doCloseX = true;
            closeOnCancel = true;
            forcePause = false;
            absorbInputAroundWindow = true;
        }

        public override Vector2 InitialSize => new(620, 670);

        private static string GroupName(CabinGroup group) => group switch
        {
            CabinGroup.Pawns => Text("Pawns", "Pions"),
            CabinGroup.Animals => Text("Animals", "Animaux"),
            CabinGroup.Mechs => Text("Mechs", "Mécas"),
            _ => Text("Away", "Absents")
        };

        private void Filters(float w)
        {
            int groups = roster.Count(CabinGroup.Away) == 0 ? 3 : 4;
            float width = (w - (groups - 1) * 8) / groups;
            string tip = Text("Show or hide this group without changing access.",
                "Afficher ou masquer ce groupe sans modifier les droits d’accès.");
            for (int i = 0; i < groups; i++)
            {
                var group = (CabinGroup)i;
                string label = $"{GroupName(group)} ({roster.Count(group)})";
                if (!ui.Filter(new Rect(i * (width + 8), 90, width, 32), label, roster.Shown(group), tip)) continue;
                roster.Toggle(group);
                scroll = default;
            }

            if (ui.Search(new Rect(0, 130, w - 308, 32), ref query, Text("Search by name", "Rechercher par nom")))
            {
                roster.Search(query);
                scroll = default;
            }
            if (ui.Button(new Rect(w - 300, 130, 146, 32), Text("Assign visible", "Cocher visibles")))
                roster.SetVisible(true);
            if (ui.Button(new Rect(w - 146, 130, 146, 32), Text("Unassign visible", "Décocher visibles")))
                roster.SetVisible(false);
        }

        public override void DoWindowContents(Rect rect)
        {
            if (!owner.CurrentLink() || revision != owner.access.Revision)
            {
                Close();
                Messages.Message(Changed, MessageTypeDefOf.RejectInput, historical:false);
                return;
            }
            float w = rect.width;
            ui.Heading(new Rect(0, 0, w - 26, 34), Title + " — " + owner.vehicle.LabelCap);
            Widgets.Label(new Rect(0, 38, w, 50), Text(
                "An empty list lets everyone in. Access covers work, hauling and entry from a seat. Anyone can still board or leave.",
                "Liste vide, accès libre. L’accès couvre le travail, le transport et l’entrée depuis un siège. Sortie et embarquement libres."));
            Filters(w);
            var outer = new Rect(0, 172, w, rect.height - 266);
            const float stride = 42f;
            var rows = roster.Visible;
            if (rows.Count == 0)
                Widgets.Label(outer, Text("No matches. Check the groups and search.", "Aucun résultat. Vérifiez les groupes et la recherche."));
            else
            {
                var view = ui.Begin(outer, ref scroll, rows.Count * stride);
                try
                {
                    int first = Math.Max(0, (int)(scroll.y / stride));
                    for (int i = first; i < rows.Count && i * stride < scroll.y + outer.height; i++)
                    {
                        var row = rows[i];
                        bool on = roster.AssignedTo(row.Id);
                        var line = new Rect(0, i * stride, view.width, stride - 4);
                        bool next = ui.Row(line, row, on, i);
                        if (next != on) roster.Set(row, next);
                    }
                }
                finally { ui.End(); }
            }

            float y = rect.height - 84;
            if (ui.Button(new Rect(w - 146, y, 146, 32), Text("Clear list", "Vider la liste")))
                roster.Clear();
            int hidden = roster.HiddenSelected;
            string status = Status(roster.Assigned);
            if (hidden > 0) status += Text($" · {hidden} hidden", $" · {hidden} masqués");
            Widgets.Label(new Rect(0, y + 4, w - 150, 30), status.Truncate(w - 150));
            if (ui.Button(new Rect(0, rect.height - 36, 132, 36), "Cancel".Translate())) Close();
            if (ui.Button(new Rect(w - 168, rect.height - 36, 168, 36), Text("Apply", "Appliquer"), true))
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
                revision, roster.Snapshot() }, (status, result, reason) =>
            {
                if (owner.game != Current.Game || status == ActionStatus.Pending) return;
                if (status != ActionStatus.Completed || result is not true)
                    Messages.Message(Changed, MessageTypeDefOf.RejectInput, historical:false);
                else
                    Messages.Message(Title + " — " + Status(roster.Assigned), MessageTypeDefOf.TaskCompletion, historical:false);
            });
        }
    }
}
