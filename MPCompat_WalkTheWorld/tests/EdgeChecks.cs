using System;
using System.Runtime.CompilerServices;
using MPCompat_WalkTheWorld;
using RimworldMultiplayer.Api;
using Verse;

internal static class EdgeChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var origin = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        var destination = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        var otherMap = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        int[] ids = { 11, 22 };

        var raid = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Attack, 48, 0f);
        raid.Receive(ActionStatus.Uncertain, null, "CT timeout", 30f);
        check(raid.Status == ActionStatus.Uncertain && raid.Deadline == 120f &&
            raid.MatchesDestination(48, 77) && !raid.MatchesDestination(47, 77),
            "CT's 30-second timeout keeps a raid eligible for read-only observation of its target");
        check(!raid.WaitForReply(119f) && raid.Reason == "CT timeout",
            "replica reconciliation preserves the original CT failure reason");

        var absentReply = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        check(absentReply.WaitForReply(34f) && !absentReply.WaitForReply(35f) &&
            absentReply.Status == ActionStatus.Uncertain && absentReply.Deadline == 95f,
            "a missing callback opens one bounded replica observation window");
        absentReply.WaitForReply(95f);
        check(absentReply.Deadline == 95f, "a missing result cannot extend observation indefinitely");

        var confirmed = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Trade, 48, 0f);
        confirmed.Receive(ActionStatus.Completed, 77, "", 5f);
        check(confirmed.Status == ActionStatus.Completed && confirmed.Deadline == 65f &&
            confirmed.MatchesDestination(48, 77) && !confirmed.MatchesDestination(48, 78),
            "a confirmed outcome requires the exact destination ID and tile");
        var rejected = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        rejected.Receive(ActionStatus.Rejected, null, "Unavailable", 5f);
        check(!rejected.WaitForReply(5f) && !rejected.MatchesDestination(48, 77),
            "a local refusal does not follow a destination replica");

        var arriving = new[] { Stubs.NewPawn(22), Stubs.NewPawn(11), Stubs.NewPawn(33) };
        check(EdgeUI.ArrivedGroup(ids, arriving) is [Pawn first, Pawn second] &&
            first.thingIDNumber == 11 && second.thingIDNumber == 22,
            "observation finds the exact selected party independent of snapshot order or unrelated pawns");
        check(EdgeUI.ArrivedGroup(ids, new[] { arriving[0], arriving[2] }) == null,
            "a partial destination snapshot does not report successful arrival");

        // Game.DeinitAndRemoveMap selects the first remaining map (or null) and
        // forces planet view. This can precede both the reply and the pawn snapshots.
        var unloaded = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        unloaded.ObserveView(origin, true, true, false);
        unloaded.ObserveView(otherMap, false, false, false);
        unloaded.Receive(ActionStatus.Completed, 77, "", 3f);
        unloaded.ObserveView(destination, false, false, false);
        check(unloaded.FollowView, "losing the current camp to automatic cleanup keeps arrival follow");
        var noMap = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        noMap.ObserveView(null, false, true, false);
        noMap.ObserveView(null, false, false, false);
        check(noMap.FollowView, "an empty map list or temporary null CurrentMap cannot cancel follow");
        noMap.ObserveView(null, false, false, true);
        check(!noMap.FollowView, "a different world selection during automatic fallback takes priority");
        var manual = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        manual.ObserveView(origin, false, true, false);
        manual.ObserveView(null, false, false, false);
        check(!manual.FollowView, "choosing the world while the source is available still cancels follow");

        var follow = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        follow.ObserveView(origin, drawingMap: true, viewedMapLoaded: true, unrelatedSelection: false);
        follow.Focus(destination);
        follow.ObserveView(destination, drawingMap: true, viewedMapLoaded: true, unrelatedSelection: false);
        check(follow.FollowView, "an unchanged origin or the travel preview can continue following the party");
        follow.ObserveView(destination, drawingMap: false, viewedMapLoaded: true, unrelatedSelection: false);
        follow.ObserveView(destination, drawingMap: true, viewedMapLoaded: true, unrelatedSelection: false);
        check(!follow.FollowView, "opening the world view during replica arrival permanently yields camera control");

        var changedMap = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Trade, 48, 0f);
        changedMap.ObserveView(otherMap, drawingMap: true, viewedMapLoaded: true, unrelatedSelection: false);
        check(!changedMap.FollowView, "trade completion respects navigation to another map");
        var changedSelection = new EdgeUI.TravelRequest(origin, ids, TravelIntent.Walk, 48, 0f);
        changedSelection.ObserveView(origin, drawingMap: true, viewedMapLoaded: true, unrelatedSelection: true);
        check(!changedSelection.FollowView, "arrival preserves a new unrelated selection on the origin map");
    }
}
