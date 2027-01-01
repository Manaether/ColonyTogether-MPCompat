using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Aetherion.CaravanPlanning;

// The original draw timer starts after PostOpen. This is a separate, single
// measurement of the initial build, including other mods' synchronous work.
internal sealed class Opening
{
    [ThreadStatic] private static Opening current;
    private readonly long start = Stopwatch.GetTimestamp();
    private Opening previous;
    private long pawns, items, supplies;
    private int lookups;
    private bool built;

    internal static void Install(Harmony harmony)
    {
        HarmonyMethod Hook(string name) => new(typeof(Opening), name);
        var type = typeof(Dialog_FormCaravan);
        harmony.Patch(AccessTools.DeclaredMethod(type, "PostOpen"),
            prefix: Hook(nameof(Begin)), finalizer: Hook(nameof(End)));
        foreach (var name in new[] { "AddPawnsToTransferables", "AddItemsToTransferables", "Notify_TransferablesChanged" })
            harmony.Patch(AccessTools.DeclaredMethod(type, name),
                prefix: Hook(nameof(StartPart)), finalizer: Hook(nameof(EndPart)));
    }

    internal static void NoteLookup()
    {
        if (current != null) current.lookups++;
    }

    private static void Begin(out Opening __state)
    {
        __state = new Opening { previous = current };
        current = __state;
    }

    private static void StartPart(out long __state) => __state = current == null ? 0 : Stopwatch.GetTimestamp();

    private static void EndPart(MethodBase __originalMethod, long __state)
    {
        if (__state == 0 || current == null) return;
        long elapsed = Stopwatch.GetTimestamp() - __state;
        switch (__originalMethod.Name)
        {
            case "AddPawnsToTransferables": current.pawns += elapsed; current.built = true; break;
            case "AddItemsToTransferables": current.items += elapsed; break;
            case "Notify_TransferablesChanged": current.supplies += elapsed; break;
        }
    }

    private static long Ms(long ticks) => ticks * 1000 / Stopwatch.Frequency;
    private static void End(Dialog_FormCaravan __instance, Opening __state, Exception __exception)
    {
        if (__state == null) return;
        current = __state.previous;
        if (!__state.built || __exception != null) return;
        Log.Message($"[Caravan Planning] open ms total={Ms(Stopwatch.GetTimestamp()-__state.start)} " +
            $"pawns={Ms(__state.pawns)} items={Ms(__state.items)} selection={Ms(__state.supplies)} " +
            $"lookups={__state.lookups} rows={__instance.transferables?.Count ?? 0}");
    }
}
