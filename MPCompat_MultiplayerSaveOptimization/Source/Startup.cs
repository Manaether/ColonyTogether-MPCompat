using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

[assembly: AssemblyVersion("0.2.0.0")]
[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_MultiplayerSaveOptimization;

[StaticConstructorOnStartup]
public static class Startup
{
    internal const string Id = "mpcompat.multiplayersaveoptimization";
    internal const string Tag = "[MPCompat_MultiplayerSaveOptimization] ";
    private static readonly Guid Core64 = new("756c567e-e714-4b13-820a-276642c1c53f");
    private static FieldInfo nextMapId, authorityComponent, host;
    private static bool disabled;

    internal static bool HasHost => host.GetValue(null) != null;

    static Startup()
    {
        if (!Multiplayer.Available) return;
        var ct = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ColonyTogether.Prototype");
        if (ct?.ManifestModule.ModuleVersionId != Core64 || Multiplayer.HostApiVersion != 12)
        {
            Log.Warning(Tag + "Unreviewed Multiplayer build. Optimization disabled.");
            return;
        }

        var harmony = new Harmony(Id);
        try
        {
            Type Ct(string name) => ct.GetType("ColonyTogether." + name, true);
            var bridge = Ct("Bridge");
            var authority = Ct("Authority");
            var component = Ct("MultiplayerGameComponent");
            RanchStore.Bind(ct);
            nextMapId = AccessTools.Field(typeof(UniqueIDsManager), "nextMapID");
            authorityComponent = AccessTools.Field(authority, "component");
            host = AccessTools.Field(bridge, "Host");
            if (nextMapId?.FieldType != typeof(int) || authorityComponent?.FieldType != component ||
                host?.FieldType != authority || !host.IsStatic) throw new MissingFieldException("Host/map bindings");

            HarmonyMethod Hook(string name) => new(typeof(Startup), name);
            harmony.Patch(AccessTools.DeclaredMethod(bridge, "StartHost", new[] { component, typeof(bool) }),
                prefix: Hook(nameof(Starting)));
            harmony.Patch(AccessTools.DeclaredMethod(authority, "BeforeServerSave", Type.EmptyTypes),
                prefix: Hook(nameof(BeforeSave)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Game), nameof(Game.DeinitAndRemoveMap), new[] { typeof(Map), typeof(bool) }),
                postfix: Hook(nameof(Removed)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameDataSaveLoader), "SaveGame", new[] { typeof(string) }),
                prefix: Hook(nameof(BeginWrite)), finalizer: Hook(nameof(EndWrite)));
            Log.Message(Tag + "Host ranch cleanup and save timing enabled.");
        }
        catch (Exception error)
        {
            disabled = true;
            harmony.UnpatchAll(Id);
            Log.Warning(Tag + "Disabled. " + error);
            return;
        }

        try
        {
            SaveScope.Install(harmony, ct);
            GravshipGrid.Install(harmony);
            Log.Message(Tag + "Dedicated save profiling enabled.");
        }
        catch (Exception error)
        {
            Log.Warning(Tag + "Dedicated save extension unavailable. " + error);
        }
    }

    private static void Starting(object __0)
    {
        if (host.GetValue(null) == null) Clean(__0, "host load");
    }

    private static void BeforeSave(object __instance)
    {
        if (__instance == host.GetValue(null)) Clean(authorityComponent.GetValue(__instance), "before save");
    }

    private static void Removed(Game __instance, Map __0)
    {
        if (__instance == Current.Game && __0 is { Disposed: true } && host.GetValue(null) is { } owner)
            Clean(authorityComponent.GetValue(owner), "map removed", __0.uniqueID);
    }

    private static void Clean(object component, string reason, int? removed = null)
    {
        try
        {
            var game = Current.Game;
            if (disabled || game?.uniqueIDsManager == null || Scribe.mode != LoadSaveMode.Inactive ||
                MapGenerator.mapBeingGenerated != null || component == null || !game.components.Contains((GameComponent)component)) return;
            var rows = RanchStore.Rows(component);
            if (rows == null) return;
            var ids = Find.Maps.Select(m => m == null || m.Disposed ? -1 : m.uniqueID).ToArray();
            int next = (int)nextMapId.GetValue(game.uniqueIDsManager);
            int removedCount = RanchStore.Compact(rows, ids, next, removed);
            if (removedCount > 0 || !removed.HasValue)
                Log.Message(Tag + $"{reason}: removed {removedCount} default ranch partitions, kept {rows.Count}.");
        }
        catch (Exception error)
        {
            disabled = true;
            Log.Warning(Tag + "Further cleanup disabled. " + error);
        }
    }

    // The timer spans cooperative yields. Do not query or change game state
    // from the save worker. The original exception must always propagate.
    private static void BeginWrite(out long __state) =>
        __state = host.GetValue(null) != null ? Stopwatch.GetTimestamp() : 0;

    private static void EndWrite(long __state, Exception __exception)
    {
        if (__state == 0) return;
        string result = __exception == null ? "returned" : "threw";
        Log.Message(Tag + $"SaveGame {result} after {Stopwatch.GetElapsedTime(__state).TotalMilliseconds:F0} ms wall time.");
    }
}
