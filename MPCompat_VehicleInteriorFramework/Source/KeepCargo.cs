using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

// A draft preference only. VIF owns the vehicle membership and the host still
// receives final row totals through the ordinary Send / Reform path.
internal static class KeepCargo
{
    private sealed class Draft
    {
        internal bool Keep = true;
        internal List<TransferableOneWay> Rows;
        internal bool Visible;
    }

    private static readonly ConditionalWeakTable<Dialog_FormCaravan, Draft> drafts = new();
    private static readonly Type selection = Bridge.Vif("VehicleInteriorFramework.InteriorCaravanSelection");
    private static readonly object states = AccessTools.DeclaredField(selection, "SelectionStates").GetValue(null);
    private static readonly MethodInfo lookup = AccessTools.Method(states.GetType(), "TryGetValue");
    private static readonly FieldInfo owners = AccessTools.Field(AccessTools.Inner(selection, "SelectionState"), "owners");
    private static readonly FieldInfo selected = AccessTools.Field(AccessTools.Inner(selection, "SelectionState"), "selected");
    internal static readonly Action<Dialog_FormCaravan> Notify = AccessTools.DeclaredMethod(typeof(Dialog_FormCaravan),
        "Notify_TransferablesChanged").CreateDelegate<Action<Dialog_FormCaravan>>();

    internal static void Install(Harmony harmony)
    {
        foreach (var method in new[] { "SelectVehicleContents", "RestoreTravelSupplies" })
            harmony.Patch(AccessTools.DeclaredMethod(selection, method),
                transpiler: new HarmonyMethod(typeof(KeepCargo), nameof(SelectionCalls)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Dialog_FormCaravan), "DoWindowContents"),
            prefix: new HarmonyMethod(typeof(KeepCargo), nameof(Draw)));
    }

    // Leave the native selected-set update, crew selection and unselected
    // vehicle filtering intact. Only the two automatic amounts are optional.
    private static IEnumerable<CodeInstruction> SelectionCalls(IEnumerable<CodeInstruction> instructions,
        MethodBase __originalMethod)
    {
        bool supplies = __originalMethod.Name == "RestoreTravelSupplies";
        var original = supplies ? AccessTools.Method(typeof(Math), nameof(Math.Max), new[] { typeof(int), typeof(int) })
            : AccessTools.DeclaredMethod(typeof(Transferable), nameof(Transferable.AdjustTo));
        var replacement = AccessTools.DeclaredMethod(typeof(KeepCargo), supplies ? nameof(Supplies) : nameof(Adjust));
        int sites = 0;
        foreach (var inst in instructions)
        {
            if (!inst.Calls(original)) { yield return inst; continue; }
            sites++;
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(inst);
            yield return new CodeInstruction(OpCodes.Call, replacement);
        }
        if (sites != 1) throw new MissingMethodException("Unexpected VIF selection code in " + __originalMethod.Name);
    }

    internal static bool Enabled(Dialog_FormCaravan dialog) => !drafts.TryGetValue(dialog, out var draft) || draft.Keep;

    private static int Supplies(int suggested, int retained, Dialog_FormCaravan dialog) =>
        Enabled(dialog) ? Math.Max(suggested, retained) : suggested;

    private static void Adjust(Transferable row, int target, Dialog_FormCaravan dialog)
    {
        if (Enabled(dialog) || row.AnyThing is Pawn) row.AdjustTo(target);
    }

    private static object State(Dialog_FormCaravan dialog)
    {
        object[] args = { dialog, null };
        return lookup.Invoke(states, args) is true ? args[1] : null;
    }

    internal static void Set(Dialog_FormCaravan dialog, bool keep)
    {
        if (Enabled(dialog) == keep || State(dialog) is not { } state) return;
        var aboard = (IDictionary)owners.GetValue(state);
        var vehicles = new HashSet<Pawn>((IEnumerable<Pawn>)selected.GetValue(state));
        drafts.GetOrCreateValue(dialog).Keep = keep;
        if (vehicles.Count == 0) return;
        foreach (var row in dialog.transferables)
        {
            long quantity = 0;
            foreach (var thing in row.things)
                if (thing != null && thing is not Pawn && aboard[thing] is Pawn owner && vehicles.Contains(owner))
                    quantity += thing.stackCount;
            if (quantity == 0) continue;
            long total = row.CountToTransfer + (keep ? quantity : -quantity);
            row.ForceTo((int)Math.Clamp(total, 0, row.GetMaximumToTransfer()));
        }
    }

    private static void Draw(Dialog_FormCaravan __instance, Rect __0)
    {
        if (!Bridge.Active || __instance.transferables == null) return;
        var draft = drafts.GetOrCreateValue(__instance);
        if (!ReferenceEquals(draft.Rows, __instance.transferables))
        {
            draft.Rows = __instance.transferables;
            draft.Visible = State(__instance) is { } state && ((IDictionary)owners.GetValue(state)).Keys
                .Cast<Thing>().Any(t => t is not Pawn);
        }
        if (!draft.Visible) return;
        bool keep = draft.Keep;
        var rect = new Rect(12f, 1f, Math.Min(270f, __0.width * 0.35f), 32f);
        var font = Text.Font;
        var anchor = Text.Anchor;
        try
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.CheckboxLabeled(rect, CargoBox.Text("Keep existing cargo", "Conserver le chargement"),
                ref keep, placeCheckboxNearText: true);
            TooltipHandler.TipRegion(rect, CargoBox.Text(
                "Include cargo already aboard selected vehicles. Quantities are final totals. Lower totals may unload cargo. Automatic travel supplies still apply.",
                "Inclure le chargement des véhicules sélectionnés. Les quantités sont des totaux. Les réduire peut décharger des objets. Les provisions automatiques restent actives si cochées."));
        }
        finally { Text.Font = font; Text.Anchor = anchor; }
        if (keep == draft.Keep) return;
        Set(__instance, keep);
        Notify(__instance);
    }
}
