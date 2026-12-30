using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

internal static partial class Behavior
{
    private static Action<int> forceDragMove;
    private static Action forceDragRelease;
    private static int forceDragStarts;
    private static int nativeForceChecks;

    private static bool CaptureForceDrag(Action<int> __2, Action __3)
    {
        forceDragStarts++;
        forceDragMove = __2;
        forceDragRelease = __3;
        return false;
    }

    private static bool LocalForcePlayer(ref int __result)
    {
        __result = 1;
        return false;
    }

    private static bool NativeForceAvailable(ref bool __result)
    {
        nativeForceChecks++;
        __result = true;
        return false;
    }

    private static void AchtungForceDrag(Harmony h, Func<string, Type> target, Type startup, Pawn pawn)
    {
        var multiType = target("ForcedMultiFloatMenuOption");
        var optionType = target("ForcedFloatMenuOption");
        var menu = Dummy(multiType);
        var option = (FloatMenuOption)Dummy(optionType);
        var scanner = new WorkGiver_GrowerSow { def = new WorkGiverDef() };
        var cell = new IntVec3(10, 0, 7);
        AccessTools.Field(multiType, "canForce").SetValue(menu, true);
        AccessTools.Field(multiType, "options").SetValue(menu, new List<FloatMenuOption> { option });
        AccessTools.Field(multiType, "forcedPawns").SetValue(menu, new List<Pawn> { pawn, pawn });
        AccessTools.Field(optionType, "forcePawn").SetValue(option, pawn);
        AccessTools.Field(optionType, "forceWorkgiver").SetValue(option, scanner);
        AccessTools.Field(optionType, "forceCell").SetValue(option, cell);
        AccessTools.Field(startup, "forceWorkActionId").SetValue(null, "test.ForceWorkAction");

        var activate = AccessTools.Method(multiType, "ActivateForceAction");
        h.Patch(activate, prefix: new HarmonyMethod(startup, "ActivateForceAction_Prefix"));
        h.Patch(AccessTools.Method(multiType, "CanForceWork"),
            prefix: new HarmonyMethod(typeof(Behavior), nameof(Controllable)));
        h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer), "LocalPlayer"),
            prefix: new HarmonyMethod(typeof(Behavior), nameof(LocalForcePlayer)));
        h.Patch(AccessTools.Method(typeof(Multiplayer), "CanControl", new[] { typeof(int), typeof(Pawn) }),
            prefix: new HarmonyMethod(typeof(Behavior), nameof(Controllable)));
        h.Patch(AccessTools.Method(target("MouseTracker"), "StartDragging"),
            prefix: new HarmonyMethod(typeof(Behavior), nameof(CaptureForceDrag)));

        var active = AccessTools.PropertyGetter(target("MultiplayerSupport"), "IsActive");
        var ct = Load("3825809806/Assemblies/ColonyTogether.Prototype.dll");
        var ctForce = ct.GetType("ColonyTogether.AchtungForcedWork");
        if (ctForce != null)
        {
            // Install CT's real transpiler and stub only its live mode check.
            var sharedGame = AccessTools.Method(ctForce, "SharedGame");
            AccessTools.Field(ctForce, "getter").SetValue(null, active);
            h.Patch(sharedGame, prefix: new HarmonyMethod(typeof(Behavior), nameof(NativeForceAvailable)));
            h.Patch(activate, transpiler: new HarmonyMethod(ctForce, "Shared"));
            Check(PatchProcessor.GetCurrentInstructions(activate).Any(i => i.Calls(sharedGame)),
                "ColonyTogether's shared force branch is present in the patched original");
        }
        else
        {
            h.Patch(active, prefix: new HarmonyMethod(typeof(Behavior), nameof(NativeForceAvailable)));
        }

        TestStub.Session = true;
        TestStub.Host = false;
        int previousRequests = requests.Count;
        Map origin = fakeMap;
        try
        {
            Check(activate.Invoke(menu, new object[] { default(Rect) }) is true && forceDragStarts == 1
                && nativeForceChecks == 0 && requests.Count == previousRequests, "Achtung guest starts only the map-aware force drag");
            Check(activate.Invoke(menu, new object[] { default(Rect) }) is true && forceDragStarts == 1,
                "Achtung held force button does not start a second drag");

            forceDragMove(4);
            fakeMap = (Map)Dummy(typeof(Map));
            forceDragRelease();
            Check(requests.Count == previousRequests + 1, "Achtung drag releases exactly one force request");
            var sent = requests[^1];
            Check(sent.Id == "test.ForceWorkAction" && sent.Args[0] is List<Pawn> pawns && pawns.SequenceEqual(new[] { pawn })
                && ReferenceEquals(sent.Args[1], origin) && ReferenceEquals(sent.Args[2], scanner.def)
                && Equals(sent.Args[3], cell) && Equals(sent.Args[4], 4),
                "Achtung force retains the original map, clicked cell and radius after a map change");
        }
        finally
        {
            fakeMap = origin;
            TestStub.Session = false;
            forceDragMove = null;
            forceDragRelease = null;
        }
    }
}
