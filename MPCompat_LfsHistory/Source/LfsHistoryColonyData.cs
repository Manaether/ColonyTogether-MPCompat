using System.Collections.Generic;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsHistory
{
    public sealed class LfsHistoryColonyData : GameComponent
    {
        private Dictionary<int, int> mapOwners = new Dictionary<int, int>();
        private List<int> ownerKeys;
        private List<int> ownerValues;

        private Dictionary<int, int> threatOwners = new Dictionary<int, int>();
        private List<int> threatOwnerKeys;
        private List<int> threatOwnerValues;

        private List<ColonyGraphRecords> graphs = new List<ColonyGraphRecords>();
        private bool sampled;

        internal ColonyGraphRecords GraphsFor(int factionId, bool create)
        {
            if (factionId < 0 || graphs == null)
                return null;
            var row = graphs.Find(g => g?.Owner == factionId);
            if (row == null && create)
            {
                row = new ColonyGraphRecords(factionId);
                graphs.Add(row);
            }
            return row;
        }

        public override void GameComponentTick()
        {
            // Use the LFS hourly cadence, plus the first active tick after loading.
            if (sampled && Find.TickManager.TicksGame % 2500 != 0)
                return;
            sampled = true;
            ColonyGraphRecords.Record(this);
        }

        public LfsHistoryColonyData(Game game)
        {
        }

        public static LfsHistoryColonyData CurrentStore => Current.Game?.GetComponent<LfsHistoryColonyData>();

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref graphs, "colonyGraphs", LookMode.Deep);
            Scribe_Collections.Look(ref mapOwners, "mapOwners", LookMode.Value, LookMode.Value, ref ownerKeys, ref ownerValues);
            Scribe_Collections.Look(ref threatOwners, "threatOwners", LookMode.Value, LookMode.Value, ref threatOwnerKeys, ref threatOwnerValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                graphs ??= new List<ColonyGraphRecords>();
                mapOwners = mapOwners ?? new Dictionary<int, int>();
                threatOwners = threatOwners ?? new Dictionary<int, int>();
                Startup.OnColonyDataLoaded();
            }
        }

        public void RecordMapOwner(int mapId, int ownerFactionId)
        {
            if (mapId < 0 || ownerFactionId < 0)
                return;

            if (!mapOwners.TryGetValue(mapId, out int existing) || existing != ownerFactionId)
            {
                mapOwners[mapId] = ownerFactionId;
                if (Multiplayer.InSession && Multiplayer.IsHost)
                {
                    Multiplayer.SendNow(this);
                }
            }
        }

        public void RecordThreatOwner(int threatId, int ownerFactionId)
        {
            if (threatId <= 0 || ownerFactionId < 0)
                return;

            if (!threatOwners.TryGetValue(threatId, out int existing) || existing != ownerFactionId)
            {
                threatOwners[threatId] = ownerFactionId;
                if (Multiplayer.InSession && Multiplayer.IsHost)
                {
                    Multiplayer.SendNow(this);
                }
            }
        }

        public static bool TryGetThreatOwner(int threatId, out int ownerFactionId)
        {
            ownerFactionId = -1;
            if (threatId <= 0)
                return false;

            LfsHistoryColonyData store = CurrentStore;
            return store != null && store.threatOwners.TryGetValue(threatId, out ownerFactionId);
        }

        public void RecordCurrentMaps()
        {
            if (Find.Maps == null)
                return;

            bool changed = false;
            foreach (Map map in Find.Maps)
            {
                if (map == null || map.ParentFaction == null || !map.ParentFaction.IsPlayer)
                    continue;

                int ownerId = map.ParentFaction.loadID;
                if (ownerId < 0)
                    continue;
                if (!mapOwners.TryGetValue(map.uniqueID, out int existing) || existing != ownerId)
                {
                    mapOwners[map.uniqueID] = ownerId;
                    changed = true;
                }
            }

            if (changed && Multiplayer.InSession && Multiplayer.IsHost)
            {
                Multiplayer.SendNow(this);
            }
        }

        public static bool TryGetMapOwner(int mapId, out int ownerFactionId)
        {
            ownerFactionId = -1;
            if (mapId < 0)
                return false;

            if (Find.Maps != null)
            {
                foreach (Map map in Find.Maps)
                {
                    if (map != null && map.uniqueID == mapId)
                    {
                        Faction parent = map.ParentFaction;
                        if (parent != null && parent.IsPlayer)
                        {
                            ownerFactionId = parent.loadID;
                            return true;
                        }
                        return false;
                    }
                }
            }

            if (HistoryBridge.TryGetSettlementMapOwner(mapId, out ownerFactionId))
                return true;

            LfsHistoryColonyData store = CurrentStore;
            return store != null && store.mapOwners.TryGetValue(mapId, out ownerFactionId);
        }
    }
}
