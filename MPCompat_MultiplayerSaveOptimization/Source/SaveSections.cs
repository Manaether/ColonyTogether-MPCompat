using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MPCompat_MultiplayerSaveOptimization;

// Exclusive timings at coarse serializer boundaries. Switching the active
// bucket avoids double counting nested components and touching individual things.
internal sealed class SaveSections
{
    private enum Part { Other, Maps, MapComponents, MapCompression, World, WorldPawns,
        WorldObjects, WorldComponents, GameComponents, Quests, History, FinalizeXml }
    private static readonly Dictionary<MethodBase, Part> parts = new();
    private static FieldInfo sliceStart;
    private static PropertyInfo work;
    private readonly double[] times = new double[Enum.GetValues<Part>().Length];
    private readonly object worker;
    private readonly long start = Stopwatch.GetTimestamp();
    private Part active;
    private double last;

    internal static void Install(Harmony h, Type capture, PropertyInfo workClock)
    {
        sliceStart = AccessTools.DeclaredField(capture, "sliceStart");
        work = workClock;
        if (sliceStart?.FieldType != typeof(long))
            throw new MissingMemberException("Capture clock");

        void Register(Type type, Part part, string name = "ExposeData")
        {
            var method = AccessTools.DeclaredMethod(type, name);
            parts.Add(method, part);
            h.Patch(method, prefix: new HarmonyMethod(typeof(SaveSections), nameof(Push)),
                finalizer: new HarmonyMethod(typeof(SaveSections), nameof(Pop)));
        }
        Register(typeof(Map), Part.Maps);
        Register(typeof(Map), Part.MapComponents, "ExposeComponents");
        Register(typeof(MapFileCompressor), Part.MapCompression, "BuildCompressedString");
        Register(typeof(World), Part.World);
        Register(typeof(WorldPawns), Part.WorldPawns);
        Register(typeof(WorldObjectsHolder), Part.WorldObjects);
        Register(typeof(World), Part.WorldComponents, "ExposeComponents");
        Register(typeof(Game), Part.GameComponents, "ExposeSmallComponents");
        Register(typeof(QuestManager), Part.Quests);
        Register(typeof(History), Part.History);
        Register(typeof(ScribeSaver), Part.FinalizeXml, "FinalizeSaving");
    }

    internal SaveSections(object capture)
    {
        worker = capture;
        last = Now();
    }

    // WorkMs covers completed slices. The worker runs only while the main
    // thread is waiting, so neither clock changes underneath a running slice.
    private double Now() => worker == null ? Stopwatch.GetElapsedTime(start).TotalMilliseconds :
        (double)work.GetValue(worker) + Stopwatch.GetElapsedTime((long)sliceStart.GetValue(worker)).TotalMilliseconds;

    private Part Switch(Part next)
    {
        double now = Now();
        var previous = active;
        times[(int)previous] += now - last;
        last = now;
        active = next;
        return previous;
    }

    private static void Push(MethodBase __originalMethod, out Part? __state)
    {
        __state = SaveScope.Writer?.Switch(parts[__originalMethod]);
    }

    private static void Pop(Part? __state)
    {
        if (__state.HasValue) SaveScope.Writer?.Switch(__state.Value);
    }

    internal void Stop() => Switch(Part.Other);
    internal string Summary() => FormattableString.Invariant($"writeMs={times.Sum():F1} sectionsMs=") +
        string.Join(" ", Enum.GetValues<Part>().Where(p => times[(int)p] > 0)
            .OrderByDescending(p => times[(int)p]).Select(p => FormattableString.Invariant($"{p}:{times[(int)p]:F1}")));
}
