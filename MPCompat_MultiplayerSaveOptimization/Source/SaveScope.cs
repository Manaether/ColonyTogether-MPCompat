using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace MPCompat_MultiplayerSaveOptimization;

// CT starts a sliced request on the main thread, writes it on a worker and
// may retry it on the main thread after releasing the tick hold.
internal static class SaveScope
{
    private sealed class Request(bool auto)
    {
        internal readonly string Label = $"#{++sequence} {(auto ? "auto" : "manual")}";
        internal readonly long Start = Stopwatch.GetTimestamp();
        internal readonly long BeforeTick = lastTick;
        internal readonly int Owner = Environment.CurrentManagedThreadId;
        internal readonly TimeSpan GcPause = GC.GetTotalPauseDuration();
        internal long Began, Released, End;
        internal string File;
        internal SaveSections Profile;
        internal int Attempts;
        internal double LongestStep, Work;
        internal bool Lost;
    }

    private static volatile Request request;
    [ThreadStatic] internal static SaveSections Writer;
    internal static bool Active => Writer != null;
    private static int sequence;
    private static long lastTick;
    private static readonly System.WeakReference<World> tickWorld = new(null);
    private static Request pending;
    private static PropertyInfo current, lost, work;
    private static bool enabled;

    internal static void Install(Harmony h, Assembly ct)
    {
        Type Ct(string name) => ct.GetType("ColonyTogether." + name, true);
        var capture = Ct("CooperativeCapture");
        current = AccessTools.Property(capture, "Current");
        lost = AccessTools.Property(capture, "Lost");
        work = AccessTools.Property(capture, "WorkMs");
        if (current == null || lost == null || work?.PropertyType != typeof(double)) throw new MissingMemberException("Capture status");

        HarmonyMethod Hook(string name) => new(typeof(SaveScope), name);
        var sliced = Ct("SlicedAutosave");
        h.Patch(AccessTools.DeclaredMethod(Ct("DedicatedServer"), "Save"),
            prefix: new HarmonyMethod(typeof(SaveScope), nameof(Begin)) { priority = Priority.First },
            finalizer: Hook(nameof(Returned)));
        h.Patch(AccessTools.DeclaredMethod(sliced, "TryStart"), postfix: Hook(nameof(Started)));
        h.Patch(AccessTools.DeclaredMethod(sliced, "Finish"), prefix: Hook(nameof(Release)), finalizer: Hook(nameof(Finished)));
        h.Patch(AccessTools.DeclaredMethod(Ct("ExactSave"), "Write"),
            prefix: Hook(nameof(Enter)), finalizer: Hook(nameof(Leave)));
        h.Patch(AccessTools.DeclaredMethod(typeof(ScribeSaver), "InitSaving", new[] { typeof(string), typeof(string) }),
            transpiler: Hook(nameof(Compact)));
        h.Patch(AccessTools.DeclaredMethod(typeof(World), "WorldTick"), postfix: Hook(nameof(Tick)));
        SaveSections.Install(h, capture, work);
        enabled = true;
    }

    private static void Begin(bool __0, out Request __state)
    {
        __state = null;
        if (enabled && request == null && Startup.HasHost)
            request = __state = new Request(__0);
    }

    private static void Returned(Request __state)
    {
        if (__state != null && __state.Began == 0) Complete(__state);
    }

    private static void Started(string __0, bool __2, bool __result, long ___began)
    {
        var run = request;
        if (!__result || !__2 || run == null || run.Owner != Environment.CurrentManagedThreadId || run.Began != 0) return;
        run.File = __0;
        run.Began = ___began;
    }

    private static void Enter(string __0, out SaveSections __state)
    {
        __state = Writer;
        Writer = null;
        var run = request;
        if (run == null || (run.File != null ? run.File != __0 : run.Owner != Environment.CurrentManagedThreadId)) return;
        run.Attempts++;
        run.Profile = Writer = new SaveSections(current.GetValue(null));
    }

    private static void Leave(SaveSections __state)
    {
        var writer = Writer;
        Writer = __state;
        writer?.Stop();
    }

    private static void Release(object __0, double ___longestMs, out Request __state)
    {
        var run = request;
        __state = null;
        if (run == null || run.Began == 0) return;
        run.Released = Stopwatch.GetTimestamp();
        __state = run;
        run.LongestStep = ___longestMs;
        run.Work = (double)work.GetValue(__0);
        run.Lost = (bool)lost.GetValue(__0);
    }

    private static void Finished(Request __state)
    {
        if (__state != null) Complete(__state);
    }

    private static double Ms(long a, long b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds;

    private static void Complete(Request run)
    {
        request = null;
        run.End = Stopwatch.GetTimestamp();
        if (run.Began == 0 && run.Attempts == 0) return; // refused by CT
        bool sliced = run.Began != 0;
        string mode = run.Lost ? "lost" : !sliced ? "sync" : run.Attempts > 1 ? "retry" : "sliced";
        bool recent = run.BeforeTick != 0 && lastTick == run.BeforeTick && Ms(lastTick, run.Start) < 1000 && pending == null;
        pending = recent ? run : null;
        double gc = (GC.GetTotalPauseDuration() - run.GcPause).TotalMilliseconds;
        var profile = run.Profile;
        run.Profile = null; // pending tick must not retain the capture or its thread
        Log.Message(Startup.Tag + string.Create(CultureInfo.InvariantCulture,
            $"{run.Label} {mode} elapsedMs={Ms(run.Start, run.End):F1} gateMs={Ms(run.Began,run.Released):F1} mainTailMs={Ms(sliced ? run.Released : run.Start, run.End):F1} sliceWorkMs={run.Work:F1} maxStepMs={run.LongestStep:F1} gcPauseMs={gc:F1} tickGapMs={(recent ? "pending" : "n/a")}"));
        if (!run.Lost && profile != null) Log.Message(Startup.Tag + run.Label + " " + profile.Summary());
    }

    // Sample completed world ticks, not attempts rejected by CT. The gap
    // includes normal tick cadence. Do not attribute a paused world to saving.
    private static void Tick(World __instance, bool __runOriginal)
    {
        if (!__runOriginal || !enabled) return;
        long now = Stopwatch.GetTimestamp();
        var run = pending;
        pending = null;
        bool same = tickWorld.TryGetTarget(out var old) && ReferenceEquals(old, __instance);
        if (!same) tickWorld.SetTarget(__instance);
        lastTick = now;
        if (run == null) return;
        string gap = same && Ms(run.End,now) < 2000 ? Ms(run.BeforeTick,now).ToString("F1", CultureInfo.InvariantCulture) : "n/a";
        Log.Message(Startup.Tag + $"{run.Label} tickGapMs={gap}");
    }

    private static IEnumerable<CodeInstruction> Compact(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var indent = AccessTools.PropertySetter(typeof(XmlWriterSettings), nameof(XmlWriterSettings.Indent));
        int i = code.FindIndex(c => c.Calls(indent));
        if (i < 0 || code.Count(c => c.Calls(indent)) != 1 || code[i].labels.Count != 0 || code[i].blocks.Count != 0)
            return code;
        code.Insert(i, new CodeInstruction(OpCodes.Ldarg_2));
        code.Insert(i+1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(SaveScope), nameof(Indent))));
        return code;
    }

    private static bool Indent(bool original, string root) => original && !(Active && root == "savegame");
}
