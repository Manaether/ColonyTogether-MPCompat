using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

// Drive the real local request poll with simulated RimWorld views and camera calls.
internal static class CameraChecks
{
    private static readonly Selector local = new();
    private static readonly WorldSelector world = new();
    private static Map current;
    private static bool drawing, busy, ignoreJump;
    private static int previews, selections;
    private static Game session;
    private static int colony = 2;

    internal static void Run(Action<bool, string> check, Map origin)
    {
        var harmony = new Harmony("isolated.wtw.camera");
        var request = AccessTools.Field(typeof(EdgeUI), "request");
        var poll = AccessTools.Method(typeof(EdgeUI), "UpdateRequest").CreateDelegate<Action<float>>();
        var originalMap = Stubs.Battle;
        var originalHere = Stubs.Here;
        void Getter(Type type, string name, string stub) =>
            harmony.Patch(AccessTools.PropertyGetter(type, name), prefix: new HarmonyMethod(typeof(CameraChecks), stub));
        try
        {
            Getter(typeof(Find), "CurrentMap", nameof(CurrentMap));
            Getter(typeof(Find), "Selector", nameof(LocalSelector));
            Getter(typeof(Find), "WorldSelector", nameof(PlanetSelector));
            Getter(typeof(WorldRendererUtility), "DrawingMap", nameof(DrawingMap));
            Getter(typeof(LongEventHandler), "AnyEventNowOrWaiting", nameof(Busy));
            Getter(typeof(Current), "ProgramState", nameof(Playing));
            harmony.Patch(AccessTools.Method(typeof(CameraJumper), "TryJump",
                new[] {typeof(IntVec3), typeof(Map), typeof(CameraJumper.MovementMode)}),
                prefix: new HarmonyMethod(typeof(CameraChecks), nameof(Preview)));
            harmony.Patch(AccessTools.Method(typeof(CameraJumper), "TryJumpAndSelect"),
                prefix: new HarmonyMethod(typeof(CameraChecks), nameof(Select)));

            var destination = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
            destination.info = new MapInfo { parent = Stubs.Town };
            destination.uniqueID = 77;
            destination.mapPawns = (MapPawns)RuntimeHelpers.GetUninitializedObject(typeof(MapPawns));
            var pawns = new List<Pawn> { Stubs.NewPawn(11) };
            AccessTools.Field(typeof(MapPawns), "pawnsSpawned").SetValue(destination.mapPawns, pawns);
            int[] ids = {11, 22};
            var walking = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
            world.SelectedObjects.Add(Stubs.Town);
            walking.RememberWorldSelection(world);
            request.SetValue(null, walking);
            Stubs.Battle = current = null;
            poll(1f);
            check(walking.FollowView && previews == 0, "automatic planet view ignores an old hidden world selection");

            // Destination exists in the replica before every traveller is visible.
            Stubs.Here = Stubs.Battle = current = destination;
            walking.Receive(ActionStatus.Completed, 77, "", 2f);
            busy = true;
            poll(2f);
            check(previews == 0 && walking.FocusedMap == null, "wait for map generation before previewing");
            busy = false;
            ignoreJump = true;
            poll(3f);
            check(previews == 1 && walking.FocusedMap == null && selections == 0,
                "an ignored preview over the current map is not marked visible");
            ignoreJump = false;
            poll(4f);
            check(previews == 2 && drawing && walking.FocusedMap == destination && selections == 0,
                "a verified preview closes planet view even when CurrentMap was already the destination");

            pawns.Add(Stubs.NewPawn(22));
            pawns[1].def.race = new RaceProperties { intelligence = Intelligence.Humanlike };
            ignoreJump = true;
            poll(5f);
            check(selections == 1 && request.GetValue(null) == walking, "a missed pawn jump keeps the local request");
            ignoreJump = false;
            poll(6f);
            check(selections == 2 && local.IsSelected(pawns[1]) && request.GetValue(null) == null,
                "the next poll selects the human traveller and finishes");

            var caravan = new EdgeUI.TravelRequest(null, ids, TravelIntent.Walk, 48, 0f) { CaravanId = 163 };
            request.SetValue(null, caravan);
            local.SelectedObjects.Clear();
            world.SelectedObjects.Clear();
            drawing = false;
            poll(1f);
            drawing = true;
            poll(2f);
            caravan.Receive(ActionStatus.Completed, 77, "", 3f);
            poll(3f);
            check(selections == 3 && local.IsSelected(pawns[1]) && request.GetValue(null) == null,
                "Walk This Tile follows a destination that became visible before the reply");

            var browsing = new EdgeUI.TravelRequest(null, ids, TravelIntent.Walk, 48, 0f) { CaravanId = 163 };
            request.SetValue(null, browsing);
            poll(1f);
            drawing = false;
            poll(2f);
            browsing.Receive(ActionStatus.Completed, 77, "", 3f);
            poll(3f);
            check(!browsing.FollowView && selections == 3 && !drawing && request.GetValue(null) == null,
                "returning to the world from an early destination before the reply keeps the player in control");

            var changed = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
            request.SetValue(null, changed);
            changed.RememberWorldSelection(world);
            drawing = false;
            world.SelectedObjects.Add(Stubs.Town);
            changed.Receive(ActionStatus.Completed, 77, "", 2f);
            poll(2f);
            check(!changed.FollowView && selections == 3 && !drawing && request.GetValue(null) == null,
                "a new world selection after camp cleanup prevents a camera jump");

            var reselect = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
            request.SetValue(null, reselect);
            reselect.RememberWorldSelection(world);
            poll(1f);
            world.SelectedObjects.Clear();
            poll(2f);
            world.SelectedObjects.Add(Stubs.Town);
            poll(3f);
            check(!reselect.FollowView, "clearing and reselecting a stale world object counts as a new choice");

            InstallLocalContext(harmony);
            Getter(typeof(Application), "isBatchMode", nameof(NotBatch));
            Getter(typeof(Time), "realtimeSinceStartup", nameof(Clock));
            current = null;
            var nextPoll = AccessTools.Field(typeof(EdgeUI), "nextPoll");
            void Frame()
            {
                nextPoll.SetValue(null, 0f);
                EdgeUI.Frame();
            }
            Frame();
            world.SelectedObjects.Clear();
            var stale = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
            stale.Receive(ActionStatus.Completed, 77, "", 2f);
            request.SetValue(null, stale);
            colony = 3;
            Frame();
            check(request.GetValue(null) == null && selections == 3 && !drawing,
                "changing colony in the same slot cancels a stale travel reply before it moves the camera");
        }
        finally
        {
            request.SetValue(null, null);
            colony = 2;
            Stubs.Battle = originalMap;
            Stubs.Here = originalHere;
            harmony.UnpatchAll(harmony.Id);
        }
    }

    internal static void InstallLocalContext(Harmony harmony)
    {
        session = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
        void Patch(System.Reflection.MethodInfo method, string prefix) =>
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(CameraChecks), prefix));
        Patch(AccessTools.PropertyGetter(typeof(Current), "Game"), nameof(GameInstance));
        Patch(AccessTools.PropertyGetter(typeof(Multiplayer), "LocalPlayer"), nameof(LocalSlot));
        Patch(AccessTools.Method(typeof(Multiplayer), "Player"), nameof(LocalPlayer));
        Patch(AccessTools.Method(typeof(Multiplayer), "PlayerKey"), nameof(PlayerKey));
    }

    private static bool CurrentMap(ref Map __result) { __result = current; return false; }
    private static bool LocalSelector(ref Selector __result) { __result = local; return false; }
    private static bool PlanetSelector(ref WorldSelector __result) { __result = world; return false; }
    private static bool DrawingMap(ref bool __result) { __result = drawing; return false; }
    private static bool Busy(ref bool __result) { __result = busy; return false; }
    private static bool Playing(ref ProgramState __result) { __result = ProgramState.Playing; return false; }
    private static bool GameInstance(ref Game __result) { __result = session; return false; }
    private static bool LocalSlot(ref int __result) { __result = 7; return false; }
    private static bool NotBatch(ref bool __result) { __result = false; return false; }
    private static bool Clock(ref float __result) { __result = 3f; return false; }
    private static bool PlayerKey(ref string __result) { __result = "probe-seat"; return false; }
    private static bool LocalPlayer(ref MpPlayer __result)
    {
        __result = (MpPlayer)Activator.CreateInstance(typeof(MpPlayer),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new object[] { 7, "probe", 0, false, false, true, colony }, null);
        return false;
    }

    private static bool Preview(Map __1)
    {
        previews++;
        if (!ignoreJump) { current = __1; drawing = true; }
        return false;
    }

    private static bool Select(GlobalTargetInfo __0)
    {
        selections++;
        if (!ignoreJump)
        {
            current = __0.Thing.Map;
            drawing = true;
            local.SelectedObjects.Clear();
            local.SelectedObjects.Add(__0.Thing);
        }
        return false;
    }
}
