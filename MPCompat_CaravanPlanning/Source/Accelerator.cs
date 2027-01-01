using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Aetherion.CaravanPlanning;

[StaticConstructorOnStartup]
internal static class Startup
{
    static Startup()
    {
        const string id = "manaether.aetherion.caravanplanning";
        var harmony = new Harmony(id);
        try
        {
            Accelerator.Install(harmony);
            Log.Message("[Caravan Planning] Caravan dialog optimizations enabled.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(id);
            Log.Warning("[Caravan Planning] Incompatible dialog. Restoring normal behavior. " + ex.GetBaseException().Message);
        }

        try
        {
            SeatReferences.Install(harmony);
        }
        catch (Exception ex)
        {
            Log.Warning("[Caravan Planning] Vehicle seat integration unavailable. " + ex.GetBaseException().Message);
        }

        void Optional(string feature, Action<Harmony> install)
        {
            var patcher = new Harmony(id + "." + feature);
            try { install(patcher); }
            catch (Exception ex)
            {
                patcher.UnpatchAll(patcher.Id);
                Log.Warning("[Caravan Planning] Disabled " + feature + " optimization. " + ex.GetBaseException().Message);
            }
        }
        Optional("inventory", InventoryPass.Install);
        Optional("local caravan lookups", LocalLookups.Install);
        Optional("opening diagnostics", Opening.Install);
        Optional("trade", TradePass.Install);
        Optional("stock", StockView.Install);
        Optional("quantity input", h =>
        {
            QuantityInput.Install(h);
            Log.Message("[Caravan Planning] Quantity input enabled. Native drag hooks preserved.");
        });
    }
}

internal static class Accelerator
{
    [ThreadStatic] private static Pass current;

    private sealed class Pass
    {
        internal Dictionary<Thing, float> prices;
        internal WorldPathing pather;
        internal PlanetTile from, to;
        internal WorldPath copy;
        internal readonly long start = Stopwatch.GetTimestamp();
        internal long sort, selection, food, eta, route, list, rows, estimates, build, buttons;
        internal long quantity, rowInfo, rowMass, columns;
        internal EventType? eventType;
        internal QuantityInput.Gesture gesture;
        internal Vector2? clickPoint;
        internal Rect? view;
        internal int drawn, skipped, fieldNumber;
    }

    // The game's first food lookup fills a static filter via SetAllow. During
    // a seat-confirmation click that can trigger CT's generic settings snapshot.
    // Read the same getter on the first Form Caravan repaint instead.
    private static bool preparedFood;
    private static void PrepareFoodFilter(EventType type)
    {
        if (preparedFood || type != EventType.Repaint) return;
        preparedFood = true;
        try { _ = Dialog_ManageFoodPolicies.FoodGlobalFilter; }
        catch (Exception ex)
        {
            Log.Warning("[Caravan Planning] Could not prepare food options. " + ex.GetBaseException().Message);
        }
    }

    // Only the two estimates in one caravan UI pass may share a search. Never
    // retain a pooled path, inventory reference, or stat between frames.
    private static void Begin(Dialog_FormCaravan __instance, out Pass __state)
    {
        __state = current;
        var evt = Event.current;
        var pass = current = new Pass { eventType = evt?.type };
        if (__instance == null || evt == null) return;
        PrepareFoodFilter(evt.type);
        pass.gesture = QuantityInput.For(__instance);
        if (evt.button != 0 ||
            evt.type is not (EventType.MouseDown or EventType.MouseUp)) return;
        if (evt.type == EventType.MouseDown) pass.gesture.Clear();
        pass.clickPoint = QuantityInput.ClickPoint(evt);
    }

    private static long nextMessage;
    private static long Milliseconds(long ticks) => ticks * 1000 / Stopwatch.Frequency;

    private static string SlowReport(long total, long sort, long selection, long food, long eta, long route) =>
        total < 80 ? null : $"[Caravan Planning] ms total={total} sort={sort} selection={selection} food={food} ETA={eta} route={route}";

    private static void End(Pass __state)
    {
        var pass = current;
        current = __state;
        if (pass?.eventType == EventType.MouseUp) pass.gesture?.Clear();
        long now = Stopwatch.GetTimestamp();
        if (pass == null || now < nextMessage) return;
        var line = SlowReport(Milliseconds(now-pass.start), Milliseconds(pass.sort), Milliseconds(pass.selection),
            Milliseconds(pass.food), Milliseconds(pass.eta), Milliseconds(pass.route));
        if (line == null) return;
        nextMessage = now + 10 * Stopwatch.Frequency;
        Log.Message(line + $" list={Milliseconds(pass.list)} rows={Milliseconds(pass.rows)} drawn={pass.drawn}" +
            $" stats={Milliseconds(pass.estimates)} rebuild={Milliseconds(pass.build)} buttons={Milliseconds(pass.buttons)}" +
            $" event={pass.eventType} countUI={Milliseconds(pass.quantity)} skipped={pass.skipped} identity={Milliseconds(pass.rowInfo)}" +
            $" rowMass={Milliseconds(pass.rowMass)} columns={Milliseconds(pass.columns)}");
    }

    private static void StartSection(out long __state) => __state = current == null ? 0 : Stopwatch.GetTimestamp();

    private static void StopSection(MethodBase __originalMethod, long __state)
    {
        if (__state == 0 || current == null) return;
        long ticks = Stopwatch.GetTimestamp() - __state;
        switch (__originalMethod.Name)
        {
            case "CacheTransferables": current.sort += ticks; break;
            case "Notify_TransferablesChanged": current.selection += ticks; break;
            case "get_DaysWorthOfFood": current.food += ticks; break;
            case "get_TicksToArrive": current.eta += ticks; break;
            case "FillMainRect": current.list += ticks; break;
            case "CalculateAndRecacheTransferables": current.build += ticks; break;
            case "DoBottomButtons": current.buttons += ticks; break;
            case "DoCountAdjustInterface": current.quantity += ticks; break;
            case "DrawTransferableInfo": current.rowInfo += ticks; break;
            case "GetMass": current.rowMass += ticks; break;
            case "DrawMass":
            case "DrawDaysUntilRot":
            case "DrawItemNutrition":
            case "DrawMarketValue": current.columns += ticks; break;
            default: current.estimates += ticks; break;
        }
    }

    // Restrict repeated count and mass reads to one visible row. This is over
    // before notifying other mods of the selection or validating departure.
    private struct Row
    {
        internal TransferableOneWay item;
        internal TransferableOneWayWidget widget;
        internal Thing thing;
        internal string animalLabel;
        internal int? maximum;
        internal float? mass;
        internal long start;
    }
    [ThreadStatic] private static Row row;

    internal static (QuantityInput.Gesture, TransferableOneWayWidget, TransferableOneWay, Vector2?) QuantityContext =>
        (current?.gesture, row.widget, row.item, current?.clickPoint);

    internal static bool RecordedClickVisible(Vector2 click) => current?.view?.Contains(click) == true;
    internal static EventType? InputEvent => current?.eventType;
    internal static int NextField() => ++current.fieldNumber;
    internal static int FieldNumber => current?.fieldNumber ?? 0;
    internal static void CountSkipped() => current.skipped++;

    internal static int? ActiveRowMaximum(Transferable item) =>
        current != null && ReferenceEquals(row.item, item) ? row.maximum : null;

    private static void StartView(Rect __0, out (Rect? view, long start) __state)
    {
        __state = default;
        if (current == null) return;
        __state = (current.view, Stopwatch.GetTimestamp());
        current.view = GUIUtility.GUIToScreenRect(__0);
    }

    private static void EndView((Rect? view, long start) __state)
    {
        if (current == null || __state.start == 0) return;
        current.view = __state.view;
        current.list += Stopwatch.GetTimestamp() - __state.start;
    }

    private static bool DrawColumns() => row.item == null || current?.eventType is null or EventType.Repaint;

    private static bool DrawIdentity() => DrawColumns() ||
        Event.current is { type: EventType.MouseDown or EventType.MouseUp } evt &&
        new Rect(40f, 0f, 24f, 24f).Contains(evt.mousePosition);

    // Adapted from arl85's caravan label in Tiny Tweaks (MIT, see ThirdPartyNotices.md).
    // Only the visible animal row gets the suffix. Search, sorting and other
    // windows also use this getter and must see the original value.
    private static void AnimalLabel(TransferableOneWay __instance, ref string __result)
    {
        if (!ReferenceEquals(row.item, __instance) || current?.eventType != EventType.Repaint ||
            __instance.things.Count != 1 || row.thing is not Pawn pawn || !pawn.RaceProps.Animal ||
            pawn.ageTracker == null) return;

        var details = $" ({pawn.GetGenderLabel()}, {pawn.ageTracker.AgeBiologicalYears})";
        if (__result.EndsWith(details, StringComparison.Ordinal)) return;
        if (pawn.Name is { Numerical: false })
            __result += $", {pawn.def.label}";
        __result += details;
        row.animalLabel = __result;
    }

    private static string AnimalHoverLabel(Transferable item) =>
        ReferenceEquals(row.item, item) ? row.animalLabel : null;

    // The native tooltip reads Label after the row scope has ended. Supply
    // the rendered text on hover only when the single-line name is clipped.
    private static void AnimalTip(Transferable __0, Rect __1)
    {
        const float labelStart = 80f; // DrawTransferableInfo's name offset
        if (AnimalHoverLabel(__0) is { } label && Mouse.IsOver(__1) &&
            Text.CalcSize(label).x > __1.width - labelStart)
            TooltipHandler.TipRegion(__1, label);
    }

    private static bool StartRow(TransferableOneWayWidget __instance, TransferableOneWay __1, out Row __state)
    {
        __state = row;
        row = default;
        var pass = current;
        if (pass == null) return true;
        if (pass.eventType is { } type && !QuantityInput.DrawRow(type)) return false;
        row = new Row {widget=__instance, item=__1, thing=__1.AnyThing, start=Stopwatch.GetTimestamp()};
        return true;
    }

    private static void EndRow(Row __state)
    {
        if (row.start != 0 && current != null)
        {
            current.rows += Stopwatch.GetTimestamp() - row.start;
            current.drawn++;
        }
        row = __state;
    }

    private static bool ReadMax(TransferableOneWay __instance, ref int __result)
    {
        if (!ReferenceEquals(row.item, __instance) || !row.maximum.HasValue) return true;
        __result = row.maximum.Value;
        return false;
    }
    private static void SaveMax(TransferableOneWay __instance, int __result)
    {
        if (ReferenceEquals(row.item, __instance)) row.maximum = __result;
    }

    private static bool SameMass(TransferableOneWayWidget widget, Thing thing) =>
        ReferenceEquals(row.widget, widget) && ReferenceEquals(row.thing, thing) && thing is not (Pawn or Corpse);
    private static bool ReadMass(TransferableOneWayWidget __instance, Thing __0, ref float __result)
    {
        if (!SameMass(__instance, __0) || !row.mass.HasValue) return true;
        __result = row.mass.Value;
        return false;
    }
    private static void SaveMass(TransferableOneWayWidget __instance, Thing __0, float __result)
    {
        if (SameMass(__instance, __0)) row.mass = __result;
    }

    private static float Price(Thing thing)
    {
        if (current == null) return thing.MarketValue;
        var prices = current.prices ??= new Dictionary<Thing,float>(ReferenceEqualityComparer.Instance);
        if (!prices.TryGetValue(thing, out float value)) prices[thing] = value = thing.MarketValue;
        return value;
    }

    private static WorldPath EstimatePath(WorldPathing pather, PlanetTile from, PlanetTile to,
        Caravan caravan, Func<float, bool> terminator)
    {
        var pass = current;
        if (pass == null || caravan != null || terminator != null)
            return pather.FindPath(from, to, caravan, terminator);

        if (pass.pather == pather && pass.from == from && pass.to == to && pass.copy != null)
        {
            var result = pass.copy;
            pass.copy = null;
            return result;
        }

        pass.copy = null;
        long start = Stopwatch.GetTimestamp();
        var path = pather.FindPath(from, to, null);
        pass.route += Stopwatch.GetTimestamp() - start;
        if (path is { Found: true } && path.NodesLeftCount == path.NodeCount)
        {
            var copy = new WorldPath { inUse = true };
            copy.NodesReversed.AddRange(path.NodesReversed);
            copy.SetupFound(path.TotalCost, path.Layer);
            pass.pather = pather;
            pass.from = from;
            pass.to = to;
            pass.copy = copy;
        }
        return path;
    }

    // Keep vanilla's per-bed loop and slot order. Other items contribute zero beds.
    private static int BedUnits(Thing thing) =>
        thing.GetInnerIfMinified() is Building_Bed bed && bed.def.building.bed_caravansCanUse
            ? thing.stackCount : 0;

    private static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> input,
        Func<CodeInstruction, bool> match, string replacement, int expected)
    {
        var code = input.ToList();
        var hits = code.Where(match).ToList();
        if (hits.Count != expected) throw new InvalidOperationException("Unexpected calls for " + replacement);
        var target = AccessTools.DeclaredMethod(typeof(Accelerator), replacement);
        foreach (var hit in hits)
        {
            hit.opcode = OpCodes.Call;
            hit.operand = target;
        }
        return code;
    }

    private static IEnumerable<CodeInstruction> Prices(IEnumerable<CodeInstruction> instructions) =>
        Replace(instructions, i => i.Calls(AccessTools.PropertyGetter(typeof(Thing), "MarketValue")), nameof(Price), 2);

    private static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> instructions) =>
        Replace(instructions, i => i.Calls(AccessTools.Method(typeof(WorldPathing), "FindPath",
            new[] {typeof(PlanetTile),typeof(PlanetTile),typeof(Caravan),typeof(Func<float,bool>)})), nameof(EstimatePath), 1);

    private static IEnumerable<CodeInstruction> Beds(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        if (code.Count(i => i.opcode == OpCodes.Isinst && Equals(i.operand, typeof(Building_Bed))) != 1)
            throw new InvalidOperationException("Unrecognized bed scan");
        return Replace(code, i => i.LoadsField(AccessTools.Field(typeof(Thing), "stackCount")), nameof(BedUnits), 1);
    }

    internal static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(Accelerator), name);
        var dialog = typeof(Dialog_FormCaravan);
        h.Patch(AccessTools.DeclaredMethod(dialog, "DoWindowContents"),
            prefix: Hook(nameof(Begin)), finalizer: Hook(nameof(End)));
        h.Patch(AccessTools.DeclaredMethod(typeof(TransferableComparer_MarketValue), "Compare"),
            transpiler: Hook(nameof(Prices)));
        void Time(MethodInfo method, HarmonyMethod replacement = null) =>
            h.Patch(method, prefix: Hook(nameof(StartSection)), finalizer: Hook(nameof(StopSection)),
                transpiler: replacement);
        Time(AccessTools.DeclaredMethod(typeof(TransferableOneWayWidget), "CacheTransferables"));
        var fill = AccessTools.DeclaredMethod(typeof(TransferableOneWayWidget), "FillMainRect");
        h.Patch(fill, prefix: Hook(nameof(StartView)), finalizer: Hook(nameof(EndView)));
        Time(AccessTools.DeclaredMethod(typeof(TransferableUIUtility), "DoCountAdjustInterface"));
        Time(AccessTools.DeclaredMethod(typeof(TransferableUIUtility), "DrawTransferableInfo"));
        h.Patch(AccessTools.DeclaredMethod(typeof(TransferableUIUtility), "DrawTransferableInfo"),
            prefix: Hook(nameof(DrawIdentity)), postfix: Hook(nameof(AnimalTip)));
        Time(AccessTools.DeclaredMethod(typeof(TransferableOneWayWidget), "GetMass"));
        foreach (var name in new[] {"DrawMass","DrawDaysUntilRot","DrawItemNutrition","DrawMarketValue"})
        {
            var column = AccessTools.DeclaredMethod(typeof(TransferableOneWayWidget), name);
            Time(column);
            h.Patch(column, prefix: Hook(nameof(DrawColumns)));
        }
        Time(AccessTools.DeclaredMethod(dialog, "CalculateAndRecacheTransferables"));
        Time(AccessTools.DeclaredMethod(dialog, "DoBottomButtons"));
        foreach (var name in new[] {"MassUsage","MassCapacity","TilesPerDay","ForagedFoodPerDay","Visibility"})
            Time(AccessTools.PropertyGetter(dialog, name));
        h.Patch(AccessTools.DeclaredMethod(typeof(TransferableOneWayWidget), "DoRow"),
            prefix: Hook(nameof(StartRow)), finalizer: Hook(nameof(EndRow)));
        var animalLabel = Hook(nameof(AnimalLabel));
        animalLabel.priority = Priority.Last;
        h.Patch(AccessTools.PropertyGetter(typeof(TransferableOneWay), nameof(TransferableOneWay.Label)),
            postfix: animalLabel);
        h.Patch(AccessTools.PropertyGetter(typeof(TransferableOneWay), "MaxCount"),
            prefix: Hook(nameof(ReadMax)), postfix: Hook(nameof(SaveMax)));
        h.Patch(AccessTools.DeclaredMethod(typeof(TransferableOneWayWidget), "GetMass"),
            prefix: Hook(nameof(ReadMass)), postfix: Hook(nameof(SaveMass)));
        Time(AccessTools.DeclaredMethod(dialog, "Notify_TransferablesChanged"));
        foreach (var name in new[] {"DaysWorthOfFood","TicksToArrive"})
            Time(AccessTools.PropertyGetter(dialog, name), Hook(nameof(Route)));
        h.Patch(AccessTools.DeclaredMethod(dialog, "SelectApproximateBestTravelSupplies"),
            transpiler: Hook(nameof(Beds)));
    }
}
