using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

// Diagnose a stuck frame without completing it, refunding it or cancelling orders.
// Samples are local to the host and disappear with the frame.
internal sealed class CabinConstruction
{
    private static readonly ConditionalWeakTable<Frame, CabinConstruction> samples = new();
    private const int Interval = 240;
    private int job = -1, tick;
    private float work;
    private bool reported;

    internal bool Stalled(int jobId, int now, float completed)
    {
        bool unchanged = jobId == job && now - tick == Interval && completed == work;
        job = jobId;
        tick = now;
        work = completed;
        if (!unchanged) reported = false;
        if (!unchanged || reported) return false;
        reported = true;
        return true;
    }

    internal static void Observe(Map map)
    {
        if (map == null || !map.IsPocketMap || map.Disposed || map.mapPawns == null ||
            Find.TickManager.TicksGame % Interval != 0 || !Bridge.Host || Bridge.Vehicle(map) == null) return;
        int now = Find.TickManager.TicksGame;
        foreach (var pawn in map.mapPawns.AllPawnsSpawned)
        {
            if (pawn.jobs?.curDriver is not JobDriver_ConstructFinishFrame driver || driver.CurToilIndex != 1 ||
                pawn.CurJob?.targetA.Thing is not Frame frame || frame.Map != map ||
                !samples.GetOrCreateValue(frame).Stalled(pawn.CurJob.loadID, now, frame.workDone)) continue;
            Log.Warning($"[MPCompat_VehicleInteriorFramework] Cabin construction stalled for {Interval} ticks. " +
                $"map={map.uniqueID} tick={now} pawn={pawn.thingIDNumber} job={pawn.CurJob.loadID} " +
                $"frame={frame.ThingID} cell={frame.Position} work={frame.workDone:R}/{frame.WorkToBuild:R} " +
                $"toilTicksLeft={driver.ticksLeftThisToil} moving={pawn.pather?.Moving} " +
                $"pathStart={pawn.pather?.curPathRequest?.TickStart} busy={pawn.stances?.FullBodyBusy}");
        }
    }
}
