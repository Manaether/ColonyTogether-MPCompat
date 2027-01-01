using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace MPCompat_VehicleInteriorFramework;

internal static partial class CaravanBridge
{
    // Use VIF's own unwrap logic for a haul continued through an interior portal.
    private static class Packing
    {
        internal static readonly Func<Job,Job> Unwrap = AccessTools.DeclaredMethod(api.Start.DeclaringType,
            "PackingJob").CreateDelegate<Func<Job,Job>>();
    }

    private static bool OurItemHaul(LordJob_FormAndSendCaravan plan, Job outer)
    {
        if (outer?.def?.defName is not ("VIF_InteriorTravel" or "VIF_CaravanHaul")) return false;
        var job = Packing.Unwrap(outer);
        return job?.def?.defName == "VIF_CaravanHaul" && job.lord == plan.lord && job.targetC.Thing is not Pawn;
    }

    // VIF normally scans every connected map for replacement stacks before
    // looking for passengers. A confirmed force has no replacement order.
    private static bool PassengerHaulsOnly(LordJob_FormAndSendCaravan __instance, Pawn pawn,
        ref int ___lastSourceRefresh, ref string ___packingProblem, ref Job __result)
    {
        if (!ForceApproved(__instance) || !Bridge.Host) return true;
        ___lastSourceRefresh = Find.TickManager.TicksGame;
        if (__instance.lord.ownedPawns.Any(p => p != pawn && !api.Vehicle.IsInstanceOfType(p))) return true;
        ___packingProblem = null;
        __result = null;
        return false;
    }

    // The host settles current hauls before acknowledging the request. Retry
    // pending safe drops after save/load or once floor space becomes available.
    private static void SettleHauls(LordJob_FormAndSendCaravan __instance, List<Pawn> ___passengers,
        bool ___sent, bool ___leaving)
    {
        if (___sent || ___leaving || !ForceApproved(__instance) || !Bridge.Host || Find.TickManager.TicksGame % 30 != 0) return;
        TryStopLoading(__instance, ___passengers);
    }

    private static void TryStopLoading(LordJob_FormAndSendCaravan plan, List<Pawn> passengers)
    {
        try { StopLoading(plan, passengers); }
        catch (Exception ex)
        {
            // Approval is already recorded. Never report that the player
            // should resubmit it or force past an unresolved active job.
            Log.WarningOnce("[MPCompat_VehicleInteriorFramework] Item haul still pending. " +
                ex.GetBaseException(), 18008305);
        }
    }

    private static void StopLoading(LordJob_FormAndSendCaravan plan, List<Pawn> passengers)
    {
        var lord = plan.lord;
        foreach (var pawn in lord.ownedPawns.ToArray())
        {
            if (pawn?.jobs is not { } jobs || pawn.lord != lord || pawn.Faction != lord.faction || !pawn.Spawned) continue;
            // Do not clear the whole queue. A rescue or boarding job may follow a pickup.
            var queue = jobs.jobQueue;
            for (int i = (queue?.Count ?? 0) - 1; i >= 0; i--)
            {
                var queued = queue[i].job;
                if (OurItemHaul(plan, queued))
                {
                    using var clock = TransitPaths.MapScope(pawn.Map);
                    jobs.EndCurrentOrQueuedJob(queued, JobCondition.InterruptForced, startNewJob: false);
                }
            }
            var current = pawn.CurJob;
            if (!OurItemHaul(plan, current)) continue;
            using var scope = TransitPaths.MapScope(pawn.Map);
            if (pawn.carryTracker?.CarriedThing is { } held)
            {
                if (held is Pawn) continue;
                // Near uses native placement and stack merging on the carrier's
                // actual map. A failed drop must not destroy or orphan the stack.
                if (!HaulSourceAllowed(plan, held, true, false, passengers) ||
                    (Bridge.Vehicle(pawn.Map) is { } vehicle && !Payload.Fits(vehicle, held, held.stackCount)) ||
                    !pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _) ||
                    pawn.carryTracker.CarriedThing != null)
                {
                    CaravanStatus.WaitingForDrop(plan);
                    continue;
                }
            }
            if (pawn.CurJob != current) continue;
            pawn.pather?.StopDead();
            jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
        }
    }
}
