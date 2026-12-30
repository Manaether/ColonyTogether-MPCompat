using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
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
        internal long sort, selection, food, eta, route;
    }

    // Only the two estimates in one caravan UI pass may share a search. Never
    // retain a pooled path, inventory reference, or stat between frames.
    private static void Begin(out Pass __state)
    {
        __state = current;
        current = new Pass();
    }

    private static long nextMessage;
    private static long Milliseconds(long ticks) => ticks * 1000 / Stopwatch.Frequency;

    private static string SlowReport(long total, long sort, long selection, long food, long eta, long route) =>
        total < 80 ? null : $"[Caravan Planning] ms total={total} sort={sort} selection={selection} food={food} ETA={eta} route={route}";

    private static void End(Pass __state)
    {
        var pass = current;
        current = __state;
        long now = Stopwatch.GetTimestamp();
        if (pass == null || now < nextMessage) return;
        var line = SlowReport(Milliseconds(now-pass.start), Milliseconds(pass.sort), Milliseconds(pass.selection),
            Milliseconds(pass.food), Milliseconds(pass.eta), Milliseconds(pass.route));
        if (line == null) return;
        nextMessage = now + 10 * Stopwatch.Frequency;
        Log.Message(line);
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
        }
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
        Time(AccessTools.DeclaredMethod(dialog, "Notify_TransferablesChanged"));
        foreach (var name in new[] {"DaysWorthOfFood","TicksToArrive"})
            Time(AccessTools.PropertyGetter(dialog, name), Hook(nameof(Route)));
        h.Patch(AccessTools.DeclaredMethod(dialog, "SelectApproximateBestTravelSupplies"),
            transpiler: Hook(nameof(Beds)));
    }
}
