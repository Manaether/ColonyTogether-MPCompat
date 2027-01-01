using System;
using System.Collections.Generic;
using System.Linq;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

internal enum CabinGroup { Pawns, Animals, Mechs, Away }

internal readonly record struct CabinRow(int Id, string Name, CabinGroup Group, Pawn Pawn = null)
{
    internal static CabinGroup Classify(Pawn pawn) => pawn.RaceProps.IsMechanoid ? CabinGroup.Mechs :
        pawn.RaceProps.Animal ? CabinGroup.Animals : CabinGroup.Pawns;
}

// The entire draft belongs to this editor. Only Snapshot() crosses the network.
internal sealed class CabinRoster
{
    private readonly List<CabinRow> rows;
    private readonly HashSet<int> selected;
    private readonly HashSet<CabinGroup> hidden = new();
    private readonly List<CabinRow> visible = new();
    private readonly int[] totals = new int[Enum.GetValues<CabinGroup>().Length];
    private string query = "";

    internal IReadOnlyList<CabinRow> Visible => visible;
    internal int Assigned => selected.Count;
    internal int HiddenSelected { get; private set; }
    internal int Count(CabinGroup group) => totals[(int)group];
    internal bool Shown(CabinGroup group) => !hidden.Contains(group);
    internal bool AssignedTo(int id) => selected.Contains(id);
    internal int[] Snapshot() => selected.OrderBy(id => id).ToArray();

    internal CabinRoster(IEnumerable<CabinRow> candidates, IEnumerable<int> assigned)
    {
        selected = assigned.ToHashSet();
        rows = candidates.OrderByDescending(row => selected.Contains(row.Id))
            .ThenBy(row => row.Name).ThenBy(row => row.Id).ToList();
        foreach (int id in selected.Except(rows.Select(row => row.Id)).OrderBy(id => id).ToArray())
            rows.Add(new(id, Text($"Away or unavailable (#{id})", $"Absent ou indisponible (n° {id})"), CabinGroup.Away));
        foreach (var row in rows) totals[(int)row.Group]++;
        Refresh();
    }

    private void Refresh()
    {
        visible.Clear();
        HiddenSelected = 0;
        foreach (var row in rows)
            if (Shown(row.Group) && row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                visible.Add(row);
            else if (selected.Contains(row.Id)) HiddenSelected++;
    }

    internal void Toggle(CabinGroup group)
    {
        if (!hidden.Add(group)) hidden.Remove(group);
        Refresh();
    }

    internal void Search(string text)
    {
        query = text.Trim();
        Refresh();
    }

    internal void Set(CabinRow row, bool on)
    {
        if (on) selected.Add(row.Id);
        else selected.Remove(row.Id);
    }

    internal void SetVisible(bool on)
    {
        foreach (var row in visible) Set(row, on);
    }

    internal void Clear()
    {
        selected.Clear();
        HiddenSelected = 0;
    }
}
