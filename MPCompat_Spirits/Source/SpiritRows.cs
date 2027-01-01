using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_Spirits;

internal enum Phase { Gathering, Cooldown, Ready, Daylight, Blocked, Home, Returned }

// Only value data crosses the network. Left is the time to the next opportunity,
// never a promise that this particular Spirit will be chosen.
internal sealed record SpiritRow(int Id,string Name,bool Elysian,Phase State,int Left,int Total,int ReturnedAt=0)
{
    internal bool Soon => State==Phase.Gathering && Left is >0 and <=60000;
    internal float Progress => Total<=0 ? 1f : Math.Clamp(1f-(float)Left/Total,0f,1f);
}

internal sealed class ReturnRecord : IExposable
{
    internal int Site, Id, Tick;
    internal string Name;
    internal bool Elysian;
    public void ExposeData()
    {
        Scribe_Values.Look(ref Site,"site");
        Scribe_Values.Look(ref Id,"id");
        Scribe_Values.Look(ref Tick,"tick");
        Scribe_Values.Look(ref Name,"name");
        Scribe_Values.Look(ref Elysian,"elysian");
    }
}

internal static partial class Bridge
{
    private static FieldInfo counter;
    internal static void BindTimer() =>
        counter=AccessTools.DeclaredField(interval.DeclaringType,"tickCounter") ??
            throw new MissingFieldException("Spirit counter");

    private static bool Elysian(Pawn pawn) => pawn.genes?.GenesListForReading
        .Any(g=>g.def?.defName=="REDS_Elysian_Gene" && g.Active)==true;

    private static string Nick(Pawn p)
    {
        var name=p.Name?.ToStringShort ?? "Spirit";
        return new string(name.Where(c=>!char.IsControl(c) && c!='<' && c!='>').Take(64).ToArray());
    }

    // NextInterval runs after the original spawn and native return letter. A read
    // or history error must never interrupt the real interval roll.
    private static void RecordReturn()
    {
        try
        {
            var pawn=frame.selected;
            int site=frame.site;
            if(site<=0 || Queue(frame.component).Contains(pawn)) return;
            var receipt=new ReturnRecord { Site=site, Id=pawn.thingIDNumber, Tick=Find.TickManager.TicksGame,
                Name=Nick(pawn), Elysian=Elysian(pawn) };
            var list=journals.GetOrCreateValue(frame.component).Returns;
            list.RemoveAll(r=>r==null || r.Id==receipt.Id);
            list.Insert(0,receipt);
            int count=0;
            list.RemoveAll(r=>r.Site==site && ++count>12);
        }
        catch(Exception ex) { Log.Warning("[MPCompat_Spirits] Cannot record return. "+ex.Message); }
    }

    internal static List<SpiritRow> Read(int site) => Rows(instance.GetValue(null) as GameComponent,site);

    internal static List<SpiritRow> Rows(GameComponent component,int site)
    {
        var rows=new List<SpiritRow>();
        if(!Host || site<=0 || component==null || Queue(component) is not { } queue) return rows;
        var journal=journals.GetOrCreateValue(component);
        int total=(int)interval.GetValue(component)+1;
        int left=Math.Max(0,total-(int)counter.GetValue(component));
        int cool=(int)eventCooldown.GetValue(component)+1-(int)eventCounter.GetValue(component);
        var seen=new HashSet<int>();
        for(int i=0;i<queue.Count;i++)
        {
            if(queue[i] is not Pawn p || p.health==null || p.Dead || p.Destroyed || p.Spawned || p.Discarded ||
                p.Faction?.def?.isPlayer!=true || p.Faction.deactivated || !seen.Add(p.thingIDNumber)) continue;
            bool home=ColonyHomes.TryResolve(p.Faction,out int owner,out _);
            if(home ? owner!=site : !ColonyHomes.HasSite(p.Faction,site)) continue;
            var phase=left>0 ? Phase.Gathering : !home ? Phase.Home : cool>0 ? Phase.Cooldown :
                journal.Waiting.GetValueOrDefault(p.thingIDNumber,Phase.Ready);
            rows.Add(new(p.thingIDNumber,Nick(p),Elysian(p),phase,phase==Phase.Cooldown ? cool : left,
                phase==Phase.Cooldown ? 0 : total));
        }
        foreach(var r in journal.Returns)
            if(r!=null && r.Site==site && seen.Add(r.Id))
                rows.Add(new(r.Id,r.Name,r.Elysian,Phase.Returned,0,0,r.Tick));
        return rows;
    }
}
