using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace MPCompat_VehicleInteriorFramework;

// VIF's transit manager runs on the world clock. PathFinder only accepts a
// queued request once TickStart is reached on the map that owns the pawn.
internal static class TransitPaths
{
    private static readonly AccessTools.FieldRef<Pawn_PathFollower, Pawn> Owner =
        AccessTools.FieldRefAccess<Pawn_PathFollower, Pawn>("pawn");
    private static MethodInfo entering;

    internal static void Install(Harmony harmony)
    {
        entering = AccessTools.DeclaredMethod(Bridge.Ct("ColonyClocks"), "Entering", new[] { typeof(Map) });
        if (entering == null || !typeof(IDisposable).IsAssignableFrom(entering.ReturnType))
            throw new MissingMethodException("ColonyClocks.Entering(Map)");
        var manager = Bridge.Vif("VehicleInteriorFramework.ConnectedMaps.InteriorTransitManager");
        harmony.Patch(AccessTools.DeclaredMethod(manager, "GameComponentTick", Type.EmptyTypes),
            transpiler: new HarmonyMethod(typeof(TransitPaths), nameof(UsePawnClock)));
    }

    private static IEnumerable<CodeInstruction> UsePawnClock(IEnumerable<CodeInstruction> instructions)
    {
        var start = AccessTools.DeclaredMethod(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.StartPath),
            new[] { typeof(LocalTargetInfo), typeof(PathEndMode) });
        var code = instructions.ToList();
        var calls = code.Where(i => i.Calls(start)).ToArray();
        // Both the approach to the entrance and the continuation after crossing.
        if (calls.Length != 2) throw new MissingMethodException("VIF transit path calls changed");
        foreach (var call in calls)
        {
            call.opcode = OpCodes.Call;
            call.operand = AccessTools.DeclaredMethod(typeof(TransitPaths), nameof(StartLocal));
        }
        return code;
    }

    internal static IDisposable MapScope(Map map) =>
        map != null && Bridge.Host ? (IDisposable)entering.Invoke(null, new object[] { map }) : null;

    private static void StartLocal(Pawn_PathFollower pather, LocalTargetInfo target, PathEndMode mode)
    {
        var map = Owner(pather)?.Map;
        using var scope = MapScope(map);
        pather.StartPath(target, mode);
    }
}
