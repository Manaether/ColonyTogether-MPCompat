using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

namespace MPCompat_VehicleInteriorFramework;

internal static class CaravanDeparture
{
    private static readonly Type Plan = Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan");
    private static readonly MethodInfo Loaded = AccessTools.DeclaredMethod(Plan, "LoadedItems");
    private static readonly MethodInfo Row = AccessTools.DeclaredMethod(Plan, "Row", new[] { typeof(Thing) });
    private static readonly ConditionalWeakTable<LordJob_FormAndSendCaravan, Belongings> records = new();

    internal static void Install(Harmony harmony, CaravanBridge.Bindings api)
    {
        if (Loaded?.ReturnType != typeof(List<Thing>) || Row?.ReturnType != typeof(TransferableOneWay))
            throw new MissingMemberException("VIF caravan cargo list");
        harmony.Patch(api.Start, prefix: Hook(nameof(BeforeStart)), postfix: Hook(nameof(AfterStart)));
        harmony.Patch(Loaded, postfix: Hook(nameof(ExcludeBelongings)));
        harmony.Patch(AccessTools.DeclaredMethod(Plan, "ExposeData"), postfix: Hook(nameof(Expose)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CaravanFormingUtility),
            nameof(CaravanFormingUtility.GetForceDepartWarningMessage)),
            transpiler: Hook(nameof(UseInteriorCounts)), postfix: Hook(nameof(AppendDifferences)));

        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(CaravanDeparture), name);
    }

    // Normal formation omits the inventory of pawns standing outside. VIF starts
    // counting it when they board, after all hauling has already finished.
    internal static void BeforeStart(List<TransferableOneWay> rows, IEnumerable<Pawn> vehicles, bool reform,
        out Belongings __state)
    {
        __state = null;
        if (reform || !Bridge.Host || vehicles.FirstOrDefault()?.Map is not { } origin) return;
        var outside = rows.Where(r => r.CountToTransfer > 0).SelectMany(r => r.things).OfType<Pawn>()
            .Where(p => p.Map == origin && !vehicles.Contains(p));
        __state = Capture(outside, rows);
    }

    internal static void AfterStart(IEnumerable<Pawn> vehicles, Belongings __state, bool __runOriginal)
    {
        if (__state == null || !__runOriginal) return;
        if (vehicles.First().GetLord()?.LordJob is LordJob_FormAndSendCaravan job && job.GetType() == Plan)
            Attach(job, __state);
    }

    internal sealed class Belongings
    {
        // Persist IDs only. Never transfer, copy or relabel the physical stacks.
        internal List<int> entries = new();
        internal readonly Dictionary<int, (int rider, int count)> byItem = new();
    }

    internal static Belongings Capture(IEnumerable<Pawn> outside, List<TransferableOneWay> rows)
    {
        var listed = rows.Where(r => r.CountToTransfer > 0).SelectMany(r => r.things).ToHashSet();
        var result = new Belongings();
        foreach (var pawn in outside)
        {
            if (pawn.inventory == null) continue;
            foreach (Thing item in pawn.inventory.innerContainer)
            {
                if (listed.Contains(item) || item.def.category != ThingCategory.Item ||
                    item.thingIDNumber <= 0 || item.stackCount <= 0) continue;
                result.entries.Add(pawn.thingIDNumber);
                result.entries.Add(item.thingIDNumber);
                result.entries.Add(item.stackCount);
            }
        }
        return result.entries.Count == 0 ? null : result;
    }

    internal static void Attach(LordJob_FormAndSendCaravan job, Belongings belongings)
    {
        records.Remove(job);
        if (belongings?.entries is not { Count: > 0 } entries || entries.Count % 3 != 0) return;
        belongings.byItem.Clear();
        for (int i = 0; i < entries.Count; i += 3)
            if (entries[i] <= 0 || entries[i + 1] <= 0 || entries[i + 2] <= 0 ||
                !belongings.byItem.TryAdd(entries[i + 1], (entries[i], entries[i + 2]))) return;
        records.Add(job, belongings);
    }

    internal static void Expose(LordJob_FormAndSendCaravan __instance)
    {
        CaravanBridge.ExposeForce(__instance);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            var saved = new Belongings();
            Scribe_Collections.Look(ref saved.entries, "aeVifCrewInventory", LookMode.Value);
            Attach(__instance, saved);
        }
        else if (Scribe.mode == LoadSaveMode.Saving && records.TryGetValue(__instance, out var saved))
            Scribe_Collections.Look(ref saved.entries, "aeVifCrewInventory", LookMode.Value);
    }

    // This is VIF's temporary packing list. Payload.Used independently weighs
    // every physical stack, including these items. Moved or enlarged stacks
    // and goods already in the vehicle at start stay under VIF's exact checks.
    private static void ExcludeBelongings(LordJob_FormAndSendCaravan __instance, List<Pawn> ___passengers,
        List<Thing> __result)
    {
        if (Bridge.Active && records.TryGetValue(__instance, out _))
            __result.RemoveAll(item => Personal(__instance, ___passengers, item));
    }

    // NextHaul periodically adds matching pawn inventory to the candidate list.
    // A personal meal must not be used to replace a missing cargo stack either.
    internal static bool Personal(LordJob_FormAndSendCaravan job, List<Pawn> passengers, Thing item) =>
        item?.ParentHolder is Pawn_InventoryTracker { pawn: { } rider } &&
        records.TryGetValue(job, out var snapshot) &&
        snapshot.byItem.TryGetValue(item.thingIDNumber, out var original) &&
        rider.thingIDNumber == original.rider && item.stackCount <= original.count &&
        passengers.Contains(rider);

    // Vanilla prints every ordered stack if a colonist lacks a vanilla gathering
    // job tag. Skip only that section of the confirmation for VIF. Leave the
    // pawn warnings, confirmation callback and host ReadyToLeave checks intact.
    private static IEnumerable<CodeInstruction> UseInteriorCounts(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var vanilla = AccessTools.DeclaredMethod(typeof(CaravanFormingUtility),
            nameof(CaravanFormingUtility.AllItemsLoadedOntoCaravan), new[] { typeof(Lord), typeof(Map) });
        code.Single(i => i.Calls(vanilla)).operand = AccessTools.DeclaredMethod(typeof(CaravanDeparture),
            nameof(SkipVanillaCargoList));
        return code;
    }

    private static bool SkipVanillaCargoList(Lord lord, Map map) =>
        (Bridge.Active && lord.LordJob?.GetType() == Plan) ||
        CaravanFormingUtility.AllItemsLoadedOntoCaravan(lord, map);

    internal static IEnumerable<(Thing item, long missing)> Differences(LordJob_FormAndSendCaravan job)
    {
        var match = Row.CreateDelegate<Func<Thing, TransferableOneWay>>(job);
        var counts = new Dictionary<TransferableOneWay, long>();
        foreach (Thing stack in (List<Thing>)Loaded.Invoke(job, null))
        {
            if (match(stack) is { } row) counts[row] = counts.GetValueOrDefault(row) + stack.stackCount;
            else yield return (stack, -stack.stackCount);
        }
        foreach (var row in job.transferables)
        {
            long missing = row.CountToTransfer - counts.GetValueOrDefault(row);
            if (missing != 0) yield return (row.things.FirstOrDefault(t => t?.def != null), missing);
        }
    }

    private static void AppendDifferences(LordJob_FormAndSendCaravan __0, ref string __result)
    {
        if (!Bridge.Active || __0?.GetType() != Plan) return;
        var missing = new List<string>();
        var excess = new List<string>();
        foreach (var (item, amount) in Differences(__0))
            (amount > 0 ? missing : excess).Add((item?.LabelNoCount ?? "?") + " x" + Math.Abs(amount));
        __result += "\n\n" + CargoBox.Text(
            "Stop loading and unloading items. Haulers set goods down on their current map. Leave with what is aboard once the crew, weight and exit checks pass.",
            "Arrêter le chargement et le déchargement. Les porteurs déposent les objets sur leur carte actuelle. Départ avec le contenu à bord après vérification de l’équipage, du poids et de la sortie.");
        if (missing.Count > 0) __result += "\n\n" + CargoBox.Text("Missing from the current load",
            "Manquant à bord") + "\n" + missing.ToLineList("- ");
        if (excess.Count > 0) __result += "\n\n" + CargoBox.Text("Extra cargo aboard",
            "Cargaison supplémentaire à bord") + "\n" + excess.ToLineList("- ");
    }
}
