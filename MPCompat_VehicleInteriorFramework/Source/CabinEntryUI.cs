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
            if (ui.Search(new Rect(0, 92, w - 308, 32), ref query, Text("Search by name or species", "Rechercher par nom ou espèce")))
            {
                roster.Search(query);
                scroll = default;
            }
            if (ui.Button(new Rect(w - 300, 92, 146, 32), Text("Assign visible", "Cocher visibles")))
                roster.SetVisible(true);
            if (ui.Button(new Rect(w - 146, 92, 146, 32), Text("Unassign visible", "Décocher visibles")))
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
            var outer = new Rect(0, 134, w, rect.height - 228);
            const float stride = 42f;
            var lines = roster.Lines;
            if (lines.Count == 0)
                Widgets.Label(outer, Text("No matches.", "Aucun résultat."));
            else
            {
                float height = lines.Count * stride;
                scroll.y = Mathf.Clamp(scroll.y, 0, Mathf.Max(0, height - outer.height));
                var view = ui.Begin(outer, ref scroll, height);
                try
                {
                    int first = Math.Max(0, (int)(scroll.y / stride));
                    for (int i = first; i < lines.Count && i * stride < scroll.y + outer.height; i++)
                    {
                        var line = lines[i];
                        float indent = (line.Section.Race == null ? 0 : 20) + (line.IsHeader ? 0 : 20);
                        var bounds = new Rect(indent, i * stride, view.width - indent, stride - 4);
                        if (line.IsHeader)
                        {
                            DrawSection(bounds, line.Section);
                            continue;
                        }

                        bool on = roster.AssignedTo(line.Row.Id);
                        bool next = ui.Row(bounds, line.Row, on, i);
                        if (next != on) roster.Set(line.Row, next);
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

        private void DrawSection(Rect bounds, CabinSection section)
        {
            string name = section.Race == null ? GroupName(section.Group) : section.Race.LabelCap.ToString();
            var (assigned, total) = roster.Tally(section);
            var (expand, toggle) = ui.Section(bounds, section, $"{name} ({assigned}/{total})",
                roster.Shown(section), assigned, total,
                Text("Expand or collapse the list.", "Développer ou replier la liste."),
                Text("Change access for every member, including hidden rows.",
                    "Modifier l’accès de tous les membres, y compris les lignes masquées."));
            if (expand) roster.Toggle(section);
            if (toggle) roster.ToggleSelection(section);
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
