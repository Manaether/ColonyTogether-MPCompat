using System;
using System.Collections.Generic;
using System.Linq;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

internal enum CabinGroup { Pawns, Animals, Mechs, Away }

internal readonly record struct CabinSection(CabinGroup Group, ThingDef Race = null);

internal readonly record struct CabinRow(int Id, string Name, CabinGroup Group, Pawn Pawn = null)
{
    internal ThingDef Species => Group is CabinGroup.Animals or CabinGroup.Mechs ? Pawn?.def : null;

    internal static CabinGroup Classify(Pawn pawn) => pawn.RaceProps.IsMechanoid ? CabinGroup.Mechs :
        pawn.RaceProps.Animal ? CabinGroup.Animals : CabinGroup.Pawns;
}

internal readonly record struct CabinLine(CabinSection Section, bool IsHeader, CabinRow Row = default);

// The entire draft belongs to this editor. Only Snapshot() crosses the network.
internal sealed class CabinRoster
{
    private readonly Dictionary<CabinSection, CabinRow[]> members = new();
    private readonly Dictionary<CabinSection, CabinSection[]> subgroups = new();
    private readonly HashSet<int> selected;
    private readonly HashSet<CabinSection> collapsed = new();
    private readonly HashSet<CabinSection> searchCollapsed = new();
    private HashSet<CabinSection> Collapsed => query.Length == 0 ? collapsed : searchCollapsed;
    private readonly HashSet<int> visibleIds = new();
    private string query = "";

    internal IReadOnlyList<CabinLine> Lines { get; private set; }
    internal IReadOnlyList<CabinRow> Visible { get; private set; }
    internal int Assigned => selected.Count;
    internal int HiddenSelected { get; private set; }
    internal bool Shown(CabinSection section) => !Collapsed.Contains(section);
    internal bool AssignedTo(int id) => selected.Contains(id);
    internal int[] Snapshot() => selected.OrderBy(id => id).ToArray();

    internal CabinRoster(IEnumerable<CabinRow> candidates, IEnumerable<int> assigned)
    {
        selected = assigned.ToHashSet();
        var rows = candidates.OrderByDescending(row => selected.Contains(row.Id))
            .ThenBy(row => row.Name).ThenBy(row => row.Id).ToList();
        foreach (int id in selected.Except(rows.Select(row => row.Id)).OrderBy(id => id).ToArray())
            rows.Add(new(id, Text($"Away or unavailable (#{id})", $"Absent ou indisponible (n° {id})"), CabinGroup.Away));

        foreach (var group in Enum.GetValues<CabinGroup>())
        {
            var section = new CabinSection(group);
            var groupRows = rows.Where(row => row.Group == group).ToArray();
            if (group == CabinGroup.Away && groupRows.Length == 0) continue;
            members.Add(section, groupRows);
            var races = groupRows.Where(row => row.Species != null).GroupBy(row => row.Species)
                .OrderBy(race => race.Key.label).ThenBy(race => race.Key.defName, StringComparer.Ordinal);
            var children = new List<CabinSection>();
            foreach (var race in races)
            {
                var child = new CabinSection(group, race.Key);
                members.Add(child, race.ToArray());
                children.Add(child);
                collapsed.Add(child);
            }
            subgroups.Add(section, children.ToArray());
        }
        Refresh();
    }

    private bool Matches(string name) => name?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;

    private bool MatchesRow(CabinRow row) => Matches(row.Name) || Matches(row.Species?.label);

    private void Refresh()
    {
        var lines = new List<CabinLine>();
        var visible = new List<CabinRow>();
        visibleIds.Clear();

        foreach (var (section, children) in subgroups)
        {
            if (query.Length > 0 && !members[section].Any(MatchesRow)) continue;
            lines.Add(new(section, true));
            if (!Shown(section)) continue;
            AddRows(section, members[section].Where(row => row.Species == null && MatchesRow(row)));

            foreach (var child in children)
            {
                var raceMatches = members[child].Where(MatchesRow).ToArray();
                if (raceMatches.Length == 0) continue;
                lines.Add(new(child, true));
                if (Shown(child)) AddRows(child, raceMatches);
            }
        }

        Lines = lines;
        Visible = visible;
        HiddenSelected = selected.Count(id => !visibleIds.Contains(id));

        void AddRows(CabinSection section, IEnumerable<CabinRow> rows)
        {
            foreach (var row in rows)
            {
                lines.Add(new(section, false, row));
                visible.Add(row);
                visibleIds.Add(row.Id);
            }
        }
    }

    internal void Toggle(CabinSection section)
    {
        if (!Collapsed.Add(section)) Collapsed.Remove(section);
        Refresh();
    }

    internal (int Selected, int Total) Tally(CabinSection section)
    {
        var rows = members[section];
        return (rows.Count(row => selected.Contains(row.Id)), rows.Length);
    }

    internal void ToggleSelection(CabinSection section)
    {
        var rows = members[section];
        bool on = rows.Any(row => !selected.Contains(row.Id));
        foreach (var row in rows) Set(row, on);
    }

    internal void Search(string text)
    {
        query = text.Trim();
        searchCollapsed.Clear();
        Refresh();
    }

    internal void Set(CabinRow row, bool on)
    {
        bool changed = on ? selected.Add(row.Id) : selected.Remove(row.Id);
        if (changed && !visibleIds.Contains(row.Id)) HiddenSelected += on ? 1 : -1;
    }

    internal void SetVisible(bool on)
    {
        foreach (var row in Visible) Set(row, on);
    }

    internal void Clear()
    {
        selected.Clear();
        HiddenSelected = 0;
    }
}
