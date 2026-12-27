using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ProgressionRoboticsQuests
{
    public sealed class ResearchQuestRecord : IExposable
    {
        public int FactionId, PreferredMapId, DelayTicks;
        public ResearchProjectDef Project;
        public QuestScriptDef Quest;
        public bool Scheduled;
        public void ExposeData()
        {
            Scribe_Values.Look(ref FactionId,"factionId",-1);
            Scribe_Values.Look(ref PreferredMapId,"preferredMapId",-1);
            Scribe_Values.Look(ref DelayTicks,"delayTicks",0);
            Scribe_Defs.Look(ref Project,"project");
            Scribe_Defs.Look(ref Quest,"quest");
            Scribe_Values.Look(ref Scheduled,"scheduled",false);
        }
    }

    public sealed class ResearchQuestStore : GameComponent
    {
        private List<ResearchQuestRecord> records = new();
        private readonly object gate = new();
        private int pending;
        private int countdown;
        public ResearchQuestStore(Game game) { }
        public static ResearchQuestStore Of => Current.Game?.GetComponent<ResearchQuestStore>();
        public override void ExposeData()
        {
            lock(gate)
            {
                Scribe_Collections.Look(ref records,"ownedResearchIncidents",LookMode.Deep);
                if(Scribe.mode==LoadSaveMode.PostLoadInit)
                {
                    records ??= new();
                    records.RemoveAll(r=>r?.Project==null || r.Quest==null || r.FactionId<=0);
                }
            }
        }
        public bool Add(int factionId,int mapId,ResearchProjectDef project,QuestScriptDef quest,int delay)
        {
            if(factionId<=0 || project==null || quest==null || delay<0) return false;
            lock(gate)
            {
                records ??= new();
                if(records.Any(r=>r?.FactionId==factionId && r.Project==project))return false;
                records.Add(new ResearchQuestRecord{FactionId=factionId,PreferredMapId=mapId,
                    Project=project,Quest=quest,DelayTicks=delay});
                Interlocked.Exchange(ref pending,1);return true;
            }
        }
        public ResearchQuestRecord[] Pending()
        {
            lock(gate)return records?.Where(r=>r!=null && !r.Scheduled).ToArray() ?? Array.Empty<ResearchQuestRecord>();
        }
        internal void MarkScheduled(ResearchQuestRecord record)
        {
            lock(gate)
            {
                record.Scheduled=true;
                Interlocked.Exchange(ref pending,1);
            }
        }
        public override void GameComponentTick()
        {
            if(!RoboticsQuestRouting.Separate||!Multiplayer.IsHost)return;
            if(countdown-- > 0) return;
            countdown=29;
            foreach(var record in Pending())
                if(RoboticsQuestRouting.TrySchedule(record)) MarkScheduled(record);
            if(Interlocked.Exchange(ref pending,0)!=0 && !Multiplayer.SendNow(this))
                Interlocked.Exchange(ref pending,1);
        }
    }
}