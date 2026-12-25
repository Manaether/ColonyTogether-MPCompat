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

        public LfsHistoryColonyData(Game game)
        {
        }

        public static LfsHistoryColonyData CurrentStore => Current.Game?.GetComponent<LfsHistoryColonyData>();

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref mapOwners, "mapOwners", LookMode.Value, LookMode.Value, ref ownerKeys, ref ownerValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                mapOwners = mapOwners ?? new Dictionary<int, int>();
            }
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

            LfsHistoryColonyData store = CurrentStore;
            return store != null && store.mapOwners.TryGetValue(mapId, out ownerFactionId);
        }
    }
}
