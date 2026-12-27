using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsResearch
{
    public sealed class ColonyQueueLine : IExposable
    {
        public string key;
        public List<ResearchProjectDef> projects = new List<ResearchProjectDef>();

        public void ExposeData()
        {
            Scribe_Values.Look(ref key, "key");
            Scribe_Collections.Look(ref projects, "projects", LookMode.Def);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                projects = projects ?? new List<ResearchProjectDef>();
                projects.RemoveAll(p => p == null);
            }
        }
    }

    public sealed class ColonyQueueRecord : IExposable
    {
        public List<ResearchProjectDef> projects = new List<ResearchProjectDef>();
        public List<ColonyQueueLine> lines = new List<ColonyQueueLine>();
        public List<ResearchProjectDef> finished = new List<ResearchProjectDef>();

        public void ExposeData()
        {
            Scribe_Collections.Look(ref projects, "projects", LookMode.Def);
            Scribe_Collections.Look(ref lines, "lines", LookMode.Deep);
            Scribe_Collections.Look(ref finished, "finished", LookMode.Def);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                projects = projects ?? new List<ResearchProjectDef>();
                // Post-load runs outside the owning colony's research scope.
                projects.RemoveAll(p => p == null);
                lines = lines ?? new List<ColonyQueueLine>();
                lines.RemoveAll(l => l == null || string.IsNullOrEmpty(l.key));
                finished = finished ?? new List<ResearchProjectDef>();
                finished.RemoveAll(p => p == null);
            }
        }
    }

    public sealed class LfsResearchColonyQueues : GameComponent
    {
        private Dictionary<int, ColonyQueueRecord> records = new Dictionary<int, ColonyQueueRecord>();
        private List<int> recordKeys;
        private List<ColonyQueueRecord> recordValues;
        private int revision;
        private int primaryFactionId = -1;

        private readonly Dictionary<int, object> liveQueues = new Dictionary<int, object>();
        private int hydratedRevision = -1;

        public LfsResearchColonyQueues(Game game)
        {
        }

        public static LfsResearchColonyQueues CurrentStore => Current.Game?.GetComponent<LfsResearchColonyQueues>();

        public int PrimaryFactionId => primaryFactionId;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref primaryFactionId, "primaryFactionId", -1);
            Scribe_Values.Look(ref revision, "revision", 0);
            Scribe_Collections.Look(ref records, "records", LookMode.Value, LookMode.Deep, ref recordKeys, ref recordValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                records = records ?? new Dictionary<int, ColonyQueueRecord>();
                hydratedRevision = -1;
            }
        }

        // ColonyTogether can scope OfPlayer to the guest before the first queue tick.
        private static readonly MethodInfo hostOwn = AccessTools.PropertyGetter("ColonyTogether.ColonyFactions:HostOwn");

        internal static int NativeOwner(Faction host, IEnumerable<Faction> factions)
        {
            if (host != null)
                return host.loadID;

            // Single-colony sessions may have no settlement data.
            int only = -1;
            if (factions != null)
            {
                foreach (Faction faction in factions)
                {
                    if (faction?.def?.isPlayer != true)
                        continue;
                    if (only >= 0)
                        return -1;
                    only = faction.loadID;
                }
            }
            return only;
        }

        public int EnsurePrimaryFactionId()
        {
            if (primaryFactionId >= 0)
                return primaryFactionId;

            if (Multiplayer.IsHost)
            {
                primaryFactionId = NativeOwner(hostOwn?.Invoke(null, null) as Faction,
                    Find.FactionManager?.AllFactionsListForReading);
            }

            return primaryFactionId;
        }

        public object GetQueueForColony(int factionId, object primaryNativeQueue)
        {
            if (primaryNativeQueue == null || Startup.ResearchQueueType == null)
                return primaryNativeQueue;

            int primaryId = EnsurePrimaryFactionId();
            if (factionId < 0 || factionId == primaryId || primaryId < 0)
                return primaryNativeQueue;

            if (hydratedRevision != revision)
            {
                // A refresh restores several colonies under one caller's research context.
                // Only CaptureFromLive can safely filter completed projects.
                foreach (KeyValuePair<int, object> pair in liveQueues)
                {
                    HydrateLive(pair.Key, pair.Value);
                }
                hydratedRevision = revision;
            }

            if (!liveQueues.TryGetValue(factionId, out object queue) || queue == null)
            {
                queue = Activator.CreateInstance(Startup.ResearchQueueType, Current.Game);
                HydrateLive(factionId, queue);
                liveQueues[factionId] = queue;
            }

            return queue;
        }

        public void CaptureFromLive(int factionId, object queue)
        {
            if (factionId < 0 || queue == null || Startup.QueueProjectsField == null
                || Startup.QueueOthersField == null || Startup.QueueFinishedField == null)
                return;

            var record = new ColonyQueueRecord();
            if (Startup.QueueProjectsField.GetValue(queue) is IEnumerable<ResearchProjectDef> projs)
            {
                foreach (ResearchProjectDef p in projs)
                {
                    if (p != null && !p.IsFinished)
                        record.projects.Add(p);
                }
            }

            if (Startup.QueueOthersField.GetValue(queue) is IEnumerable others)
            {
                foreach (object line in others)
                {
                    if (line == null)
                        continue;

                    var key = Startup.QueueLineKeyField.GetValue(line) as string;
                    if (string.IsNullOrEmpty(key))
                        continue;

                    var copy = new ColonyQueueLine { key = key };
                    if (Startup.QueueLineProjectsField.GetValue(line) is IEnumerable<ResearchProjectDef> lineProjs)
                    {
                        foreach (ResearchProjectDef p in lineProjs)
                        {
                            if (p != null && !p.IsFinished)
                                copy.projects.Add(p);
                        }
                    }
                    record.lines.Add(copy);
                }
            }

            if (Startup.QueueFinishedField.GetValue(queue) is IEnumerable<ResearchProjectDef> fin)
            {
                foreach (ResearchProjectDef p in fin)
                {
                    if (p != null)
                        record.finished.Add(p);
                }
            }

            records[factionId] = record;
            revision++;
            hydratedRevision = revision;

            if (Multiplayer.InSession && Multiplayer.IsHost)
            {
                Multiplayer.SendNow(this);
            }
        }

        public void HydrateLive(int factionId, object queue)
        {
            if (queue == null || Startup.QueueProjectsField == null
                || Startup.QueueOthersField == null || Startup.QueueFinishedField == null
                || Startup.QueueLineType == null)
                return;

            if (!records.TryGetValue(factionId, out ColonyQueueRecord record) || record == null)
            {
                record = new ColonyQueueRecord();
            }

            if (Startup.QueueProjectsField.GetValue(queue) is List<ResearchProjectDef> projs)
            {
                projs.Clear();
                foreach (ResearchProjectDef p in record.projects)
                {
                    if (p != null)
                        projs.Add(p);
                }
            }

            if (Startup.QueueOthersField.GetValue(queue) is IList others)
            {
                others.Clear();
                foreach (ColonyQueueLine line in record.lines)
                {
                    if (line == null || string.IsNullOrEmpty(line.key))
                        continue;

                    object instance = Activator.CreateInstance(Startup.QueueLineType);
                    Startup.QueueLineKeyField.SetValue(instance, line.key);
                    if (Startup.QueueLineProjectsField.GetValue(instance) is List<ResearchProjectDef> lineProjs)
                    {
                        lineProjs.Clear();
                        foreach (ResearchProjectDef p in line.projects)
                        {
                            if (p != null)
                                lineProjs.Add(p);
                        }
                    }
                    others.Add(instance);
                }
            }

            if (Startup.QueueFinishedField.GetValue(queue) is List<ResearchProjectDef> fin)
            {
                fin.Clear();
                foreach (ResearchProjectDef p in record.finished)
                {
                    if (p != null)
                        fin.Add(p);
                }
            }
        }

        public static void ReadCounts(object queue, out int projectsCount, out int finishedCount)
        {
            projectsCount = 0;
            finishedCount = 0;
            if (queue == null)
                return;

            if (Startup.QueueProjectsField?.GetValue(queue) is ICollection p)
                projectsCount = p.Count;
            if (Startup.QueueFinishedField?.GetValue(queue) is ICollection f)
                finishedCount = f.Count;
        }
    }
}
