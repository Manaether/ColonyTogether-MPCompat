using System;
using System.Collections.Generic;
using System.Threading;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_TechAdvancing
{
    public sealed class TechEntry : IExposable
    {
        public TechLevel Original, Baseline, A, B, Level;
        public void ExposeData()
        {
            Scribe_Values.Look(ref Original, "original");
            Scribe_Values.Look(ref Baseline, "baseline");
            Scribe_Values.Look(ref A, "ruleA");
            Scribe_Values.Look(ref B, "ruleB");
            Scribe_Values.Look(ref Level, "level");
        }
        internal bool Equivalent(TechEntry e) => e != null && Original == e.Original && Baseline == e.Baseline &&
            A == e.A && B == e.B && Level == e.Level;
    }

    public sealed class TechState : GameComponent
    {
        private Dictionary<int, TechEntry> entries = new();
        private List<int> keys;
        private List<TechEntry> values;
        private readonly object gate = new();
        private int pending = 1;
        private int countdown;
        private int sendPending;
        private bool failed;
        public TechState(Game game) { }
        public static TechState Of => Current.Game?.GetComponent<TechState>();
        public override void ExposeData()
        {
            lock (gate)
            {
                Scribe_Collections.Look(ref entries, "colonyTechnology", LookMode.Value, LookMode.Deep, ref keys, ref values);
                if (Scribe.mode == LoadSaveMode.PostLoadInit) entries ??= new();
            }
        }
        public TechEntry Read(int factionId)
        {
            lock (gate) return entries != null && entries.TryGetValue(factionId, out var value) ? value : null;
        }
        internal bool Record(int factionId, TechEntry value)
        {
            if (factionId < 0 || value == null) return false;
            lock (gate)
            {
                entries ??= new();
                if (entries.TryGetValue(factionId, out var old) && value.Equivalent(old)) return false;
                entries[factionId] = value;
                Interlocked.Exchange(ref sendPending, 1);
                return true;
            }
        }
        internal void Dirty() => Interlocked.Exchange(ref pending, 1);
        public override void GameComponentTick()
        {
            if (!ScopedTech.Separate || !Multiplayer.IsHost) return;
            if (countdown-- <= 0 || Interlocked.Exchange(ref pending, 0) != 0)
            {
                // Both research completion and configuration changes eventually
                // arrive here; independent research managers are read only on
                // the main game tick, not in map-worker Harmony callbacks.
                countdown = 119;
                Interlocked.Exchange(ref pending, 0);
                try { ScopedTech.Refresh(this); }
                catch(Exception e)
                {
                    if(!failed)Log.Warning("[MPCompat_TechAdvancing] Scoped level refresh failed: "+e.Message);
                    failed=true;
                }
            }
            if (Interlocked.Exchange(ref sendPending, 0) != 0 && !Multiplayer.SendNow(this))
                Interlocked.Exchange(ref sendPending, 1);
        }
    }
}