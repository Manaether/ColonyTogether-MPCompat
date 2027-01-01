using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Aetherion.CaravanPlanning;

using Rows = List<TransferableOneWay>;

internal static class InventoryPass
{
    // AddToTransferables only appends rows during a rebuild. TransferAsOne rejects
    // different outer defs before unwrapping minified items. Keep its full logic,
    // including modded restrictions, within each bucket in original order.
    private sealed class Build
    {
        internal Rows source;
        internal int indexed;
        internal readonly Dictionary<ThingDef, Rows> buckets = new(ReferenceEqualityComparer.Instance);
    }
    [ThreadStatic] private static Build build;

    private static void StartBuild(out Build __state)
    {
        __state = build;
        build = new();
    }
    private static void EndBuild(Build __state) => build = __state;

    private static TransferableOneWay Match(Thing thing, Rows rows, TransferAsOneMode mode)
    {
        var b = build;
        if (b == null || rows == null || thing?.def == null || mode != TransferAsOneMode.PodsOrCaravanPacking)
            return TransferableUtility.TransferableMatching(thing, rows, mode);
        if (!ReferenceEquals(b.source, rows) || b.indexed > rows.Count)
        {
            b.source = rows;
            b.indexed = 0;
            b.buckets.Clear();
        }
        while (b.indexed < rows.Count)
        {
            var row = rows[b.indexed++];
            var def = row?.AnyThing?.def;
            if (def == null) continue;
            if (!b.buckets.TryGetValue(def, out var group)) b.buckets.Add(def, group = new());
            group.Add(row);
        }
        if (!b.buckets.TryGetValue(thing.def, out var candidates)) return null;
        using var lookup = LocalLookups.Enter();
        return TransferableUtility.TransferableMatching(thing, candidates, mode);
    }

    private static IEnumerable<CodeInstruction> MatchByDef(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var original = AccessTools.DeclaredMethod(typeof(TransferableUtility), "TransferableMatching",
            generics: new[] {typeof(TransferableOneWay)});
        var call = code.Single(i => i.Calls(original));
        call.operand = AccessTools.DeclaredMethod(typeof(InventoryPass), nameof(Match));
        return code;
    }

    // Only classify membership. Counts, bed slots, equipment, food quality and
    // ownership are always read by vanilla from the original live objects.
    private static readonly AccessTools.FieldRef<List<Thing>, int> Version =
        AccessTools.FieldRefAccess<List<Thing>, int>("_version");
    private struct Entry
    {
        private TransferableOneWay owner;
        internal List<Thing> items;
        internal int revision;
        internal bool pawn, bed;
        internal ThingDef def;
        internal bool supplies;

        internal bool Refresh(TransferableOneWay row)
        {
            var list = row.things;
            int version = Version(list);
            var first = row.ThingDef;
            if (ReferenceEquals(owner, row) && ReferenceEquals(list, items) &&
                revision == version && ReferenceEquals(def, first)) return false;
            owner = row;
            items = list;
            revision = version;
            def = first;
            pawn = bed = false;
            foreach (var item in list)
            {
                pawn |= item is Pawn;
                bed |= item is Building_Bed or MinifiedThing;
            }
            supplies = def != null && (def.IsIngestible || def == ThingDefOf.HemogenPack ||
                def.thingCategories?.Contains(ThingCategoryDefOf.Medicine) == true);
            return true;
        }
    }

    private sealed class Selection
    {
        internal Rows source;
        internal readonly Rows pawns = new(), beds = new(), supplies = new();
        private Entry[] entries = Array.Empty<Entry>();
        internal void Refresh(Rows rows)
        {
            source = rows;
            // Only reuse membership. Always check row identity and each stack list
            // revision, including replacements that leave the row count unchanged.
            bool dirty = entries.Length != rows.Count;
            if (dirty) Array.Resize(ref entries, rows.Count);
            for (int i = 0; i < rows.Count; i++) dirty |= entries[i].Refresh(rows[i]);
            if (!dirty) return;
            pawns.Clear();
            beds.Clear();
            supplies.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                ref var entry = ref entries[i];
                if (entry.pawn) pawns.Add(row);
                if (entry.bed) beds.Add(row);
                if (entry.supplies) supplies.Add(row);
            }
        }
    }

    private static readonly ConditionalWeakTable<Rows,Selection> indexes = new();
    [ThreadStatic] private static Selection current;

    private static void StartSelection(Dialog_FormCaravan __instance, out Selection __state)
    {
        __state = current;
        var rows = __instance.transferables;
        current = null;
        if (rows == null) return;
        var next = __state == null ? indexes.GetValue(rows, static _ => new Selection()) : new Selection();
        next.Refresh(rows);
        current = next;
    }
    private static void EndSelection(Selection __state) => current = __state;
    private static Rows Pawns(Rows rows) => current?.source == rows && rows != null ? current.pawns : rows;
    private static Rows Beds(Rows rows) => current?.source == rows && rows != null ? current.beds : rows;
    private static Rows Supplies(Rows rows) => current?.source == rows && rows != null ? current.supplies : rows;

    // In 1.7 the first three reads feed the medicine, food and hemogen filters,
    // four reads drive the bed loop and the final one collects travelling pawns.
    // Leave the pawn collector and the separate food/mass calculations untouched.
    private static IEnumerable<CodeInstruction> Narrow(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        bool escorts = __originalMethod.Name == "Notify_TransferablesChanged";
        var field = AccessTools.Field(typeof(Dialog_FormCaravan), "transferables");
        var code = instructions.ToList();
        if (code.Count(i => i.LoadsField(field)) != (escorts ? 2 : 8))
            throw new InvalidOperationException("Unexpected selection loop layout");
        int read = 0;
        foreach (var instruction in code)
        {
            yield return instruction;
            if (!instruction.LoadsField(field)) continue;
            read++;
            if (!escorts && read == 8) continue;
            yield return CodeInstruction.Call(typeof(InventoryPass), escorts ? nameof(Pawns) :
                read <= 3 ? nameof(Supplies) : nameof(Beds));
        }
    }

    internal static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(InventoryPass), name);
        MethodInfo Dialog(string name) => AccessTools.DeclaredMethod(typeof(Dialog_FormCaravan), name);
        h.Patch(Dialog("CalculateAndRecacheTransferables"), prefix: Hook(nameof(StartBuild)), finalizer: Hook(nameof(EndBuild)));
        h.Patch(Dialog("AddToTransferables"), transpiler: Hook(nameof(MatchByDef)));
        h.Patch(Dialog("Notify_TransferablesChanged"), prefix: Hook(nameof(StartSelection)),
            transpiler: Hook(nameof(Narrow)), finalizer: Hook(nameof(EndSelection)));
        h.Patch(Dialog("SelectApproximateBestTravelSupplies"), transpiler: Hook(nameof(Narrow)));
    }
}
