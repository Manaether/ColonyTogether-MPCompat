using System;
using System.Collections.Generic;
using System.Threading;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ProgressionAgriculture
{
    // One entry per ColonyTogether ownership group, not a local player slot,
    // a map ID or a globally shared native crop list.
    public sealed class CropGroup : IExposable
    {
        public HashSet<ThingDef> crops = new HashSet<ThingDef>();
        public void ExposeData()
        {
            Scribe_Collections.Look(ref crops, "crops", LookMode.Def);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                crops ??= new HashSet<ThingDef>();
                crops.Remove(null);
            }
        }
    }

    public sealed class CropUnlockStore : GameComponent
    {
        private Dictionary<int, CropGroup> groups = new Dictionary<int, CropGroup>();
        private List<int> groupKeys;
        private List<CropGroup> groupValues;
        private readonly object gate = new object();
        private int pending;
        private int tickCountdown;

        public CropUnlockStore(Game game) { }

        public static CropUnlockStore Of => Current.Game?.GetComponent<CropUnlockStore>();

        public override void ExposeData()
        {
            lock (gate)
            {
                Scribe_Collections.Look(ref groups, "groupCrops", LookMode.Value, LookMode.Deep, ref groupKeys, ref groupValues);
                if (Scribe.mode == LoadSaveMode.PostLoadInit)
                    groups ??= new Dictionary<int, CropGroup>();
            }
        }

        public bool Has(int group, ThingDef crop)
        {
            if (group <= 0 || crop == null) return false;
            lock (gate)
                return groups != null && groups.TryGetValue(group, out CropGroup value) && value?.crops?.Contains(crop) == true;
        }

        internal bool RecordUnlock(int group, ThingDef crop)
        {
            if (group <= 0 || crop == null) return false;
            lock (gate)
            {
                groups ??= new Dictionary<int, CropGroup>();
                if (!groups.TryGetValue(group, out CropGroup value) || value == null)
                    groups[group] = value = new CropGroup();
                value.crops ??= new HashSet<ThingDef>();
                if (!value.crops.Add(crop)) return false;
                Interlocked.Exchange(ref pending, 1);
                return true;
            }
        }

        public override void GameComponentTick()
        {
            // The unlock can be completed in a map worker. Request component
            // replication from the main game tick rather than from that worker.
            if (Volatile.Read(ref pending) == 0 || !Multiplayer.InSession || !Multiplayer.IsHost)
                return;
            if (tickCountdown-- > 0) return;
            tickCountdown = 30;
            if (Interlocked.Exchange(ref pending, 0) != 0 && !Multiplayer.SendNow(this))
                Interlocked.Exchange(ref pending, 1);
        }
    }
}
