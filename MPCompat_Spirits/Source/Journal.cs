using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_Spirits;

internal sealed class Journal
{
    private bool readRequest;
    private Recovery request;
    private List<Pawn> fresh = new();
    private int retry;
    private bool warned;

    internal readonly Dictionary<int,Phase> Waiting = new();
    internal List<ReturnRecord> Returns = new();

    internal void Expose()
    {
        if(Scribe.mode!=LoadSaveMode.Saving || Returns.Count>0)
        {
            Scribe_Collections.Look(ref Returns,"aeSpiritReturns",LookMode.Deep);
            Returns ??= new();
        }
        // REDSpirit writes destroyed references as null. Preserve only actual
        // notifications witnessed after installation, including the save gap
        // between a kill and the next component tick.
        if (Scribe.mode == LoadSaveMode.Saving && fresh.Count == 0) return;
        Scribe_Collections.Look(ref fresh,"aeSpiritDeaths",true,LookMode.Reference);
        fresh ??= new List<Pawn>();
    }

    internal void Observe(Pawn pawn)
    {
        if(fresh.Contains(pawn)) return;
        fresh.Add(pawn);
        retry = 0;
    }

    internal bool Due(int tick) => !readRequest || ((request != null || fresh.Count != 0) && tick >= retry);

    internal void Pump(ThingOwner queue, List<Pawn> pending)
    {
        if(queue == null || pending == null) return;
        retry = Find.TickManager.TicksGame + 2500;
        if(!readRequest)
        {
            readRequest = true;
            try { request = Recovery.Local(); }
            catch(Exception e) { Log.Warning("[MPCompat_Spirits] Cannot load server request. " + e.Message); }
        }
        if(request != null)
        {
            try
            {
                if(ProcessRequest(queue,pending)) request = null;
            }
            catch(Exception error)
            {
                Warn("Request deferred. " + error);
            }
        }
        for(int i=fresh.Count-1;i>=0;i--)
        {
            var pawn = fresh[i];
            try
            {
                if(Death.Identify(pawn) == null || queue.Contains(pawn))
                {
                    fresh.RemoveAt(i);
                    continue;
                }
                if(!ColonyHomes.TryResolve(pawn.Faction,out _,out _)) continue;
                if(pawn.Corpse == null && !Find.WorldPawns.AllPawnsDead.Contains(pawn)) continue;
                if(QueuePawn(pawn,queue,pending)) fresh.RemoveAt(i);
            }
            catch(Exception error)
            {
                Warn("Interrupted death handling. " + error);
            }
        }
    }

    private void Warn(string message)
    {
        if(warned) return;
        warned = true;
        Log.Warning("[MPCompat_Spirits] " + message);
    }

    // Only the private server request may initiate a historical lookup.
    // Once queued, the pawn is alive and no longer a dead world pawn.
    // A later death has a different despawn tick and cannot reuse this request.
    private bool ProcessRequest(ThingOwner queue,List<Pawn> pending)
    {
        if(Find.World.info.persistentRandomValue != request.World) return true;
        var id = request.Expected.PawnId;
        if(queue.Any(t=>t.thingIDNumber==id)) return true;
        var matches = Find.WorldPawns.AllPawnsDead.Where(p=>p?.thingIDNumber==id).Take(2).ToList();
        if(matches.Count!=1 || Death.Identify(matches[0]) is not Death actual || actual!=request.Expected ||
           matches[0].Corpse != null || matches[0].holdingOwner != null)
        {
            Log.Warning("[MPCompat_Spirits] No unique matching lost Spirit. Request ignored.");
            return true;
        }
        var pawn = matches[0];
        if(!ColonyHomes.TryResolve(pawn.Faction,out int site,out _))
        {
            Warn("Waiting for the exact active colony and its loaded home. No pawn changed.");
            return false;
        }
        if(!request.Matches(Find.World.info.persistentRandomValue,site,actual)) return true;
        return QueuePawn(pawn,queue,pending);
    }

    internal static bool QueuePawn(Pawn pawn,ThingOwner queue,List<Pawn> pending)
    {
        if(queue.Contains(pawn) || !queue.CanAcceptAnyOf(pawn,false) ||
           pawn.Corpse is UnnaturalCorpse || (pawn.Corpse == null && pawn.holdingOwner != null)) return false;
        using var scope = Multiplayer.ColonyScope(pawn.Faction);
        if(Faction.OfPlayerSilentFail != pawn.Faction) return false;
        return Transfer(pawn,queue,pending,Find.WorldPawns);
    }

    internal static bool Transfer(Pawn pawn,ThingOwner queue,List<Pawn> pending,WorldPawns world)
    {
        if(!pawn.Dead || pawn.Discarded || pawn.Spawned || queue.Contains(pawn)) return false;
        try
        {
            if(!ResurrectionUtility.TryResurrect(pawn,new ResurrectionParams {
                dontSpawn=true, restoreMissingParts=true, removeDiedThoughts=false
            }) || pawn.Dead || pawn.Spawned || pawn.Destroyed) return false;
            if(world.Contains(pawn)) world.RemovePawn(pawn);
            if(!queue.TryAdd(pawn,false) || !queue.Contains(pawn) || pawn.holdingOwner != queue)
                throw new InvalidOperationException("Spirits rejected the recovered pawn");
            pending.RemoveAll(p=>ReferenceEquals(p,pawn));
            Log.Message("[MPCompat_Spirits] Queued pawn " + pawn.thingIDNumber + " for its colony's next eligible return.");
            return true;
        }
        finally
        {
            // A third-party insertion failure must never leave a living pawn
            // outside every holder or registered as a dead world pawn.
            if(!pawn.Dead && !pawn.Spawned && !pawn.Destroyed && pawn.holdingOwner == null)
            {
                if(world.Contains(pawn)) world.RemovePawn(pawn);
                world.PassToWorld(pawn,PawnDiscardDecideMode.KeepForever);
            }
        }
    }
}
