using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WH40k
{
    // Native MIM keys identify an item, not its owner. Keep its exact key but
    // namespace it by ColonyTogether's durable ownership group (not player/map).
    public sealed class RequisitionCooldownStore : GameComponent
    {
        private Dictionary<string, int> ready = new Dictionary<string, int>();
        private List<string> keys;
        private List<int> values;
        private readonly object gate = new object();
        // Local staging only. MIM prunes its dictionary during PostLoadInit,
        // before any host/world-clock migration can safely run.
        private Dictionary<string, int> beforePrune;
        // Saved only if the host must wait for CT clock startup. Keep the
        // original map ticks separate from all published world deadlines.
        private Dictionary<string, int> deferredLegacy;
        private volatile bool initialized;
        private const string Migrated = "legacy";
        private int pending;
        private int retryDelay;

        public RequisitionCooldownStore(Game game) { }

        internal static RequisitionCooldownStore Of => Current.Game?.GetComponent<RequisitionCooldownStore>();

        public override void ExposeData()
        {
            // A paused host may save before the first simulation tick.
            if (Scribe.mode == LoadSaveMode.Saving && !initialized && RequisitionCooldownSync.Installed &&
                Multiplayer.InSession && Multiplayer.IsHost)
                EnsureMigrated();
            lock (gate)
            {
                if (Scribe.mode != LoadSaveMode.Saving || deferredLegacy != null)
                    Scribe_Collections.Look(ref deferredLegacy, "wh40kDeferredLegacyV1", LookMode.Value, LookMode.Value);
                Scribe_Collections.Look(ref ready, "wh40kColonyRequisitionReadyV1",
                    LookMode.Value, LookMode.Value, ref keys, ref values);
                if (Scribe.mode == LoadSaveMode.PostLoadInit)
                    ready ??= new Dictionary<string, int>();
            }
        }

        internal static string ScopedKey(int colony, string key) =>
            colony.ToString(CultureInfo.InvariantCulture) + ":" + key;

        internal void CaptureBeforePrune(Dictionary<string, int> native)
        {
            lock (gate)
                beforePrune = new Dictionary<string, int>(native);
        }

        // All valid scoped keys start with an integer. The nonnumeric marker
        // also records an empty migration and travels in the same CT snapshot.
        internal bool EnsureMigrated()
        {
            lock (gate)
            {
                if (ready == null) return false;
                if (ready.ContainsKey(Migrated))
                {
                    beforePrune = deferredLegacy = null;
                    initialized = true;
                    return true;
                }
                if (!Multiplayer.IsHost || (Scribe.mode != LoadSaveMode.Inactive && Scribe.mode != LoadSaveMode.Saving))
                    return false;
                bool? separated = RequisitionCooldownSync.Separation;
                if (separated != true)
                {
                    // Preserve a captured snapshot across an early save. An
                    // explicitly shared game continues with MIM's native data.
                    if (separated == null && Scribe.mode == LoadSaveMode.Saving)
                        deferredLegacy ??= beforePrune;
                    return false;
                }
                var native = deferredLegacy ?? beforePrune ?? RequisitionCooldownSync.NativeReady();
                if (native == null) return false;
                if (native.Count > 0)
                {
                    int world = RequisitionCooldownSync.WorldNow();
                    int? source = RequisitionCooldownSync.LegacyClock(world, out bool ambiguous);
                    if (!source.HasValue)
                    {
                        deferredLegacy ??= new Dictionary<string, int>(native);
                        return false;
                    }
                    var limits = ambiguous ? RequisitionCooldownSync.CooldownLimits() : null;
                    foreach (var pair in native)
                    {
                        long remaining = (long)pair.Value - source.Value;
                        if (remaining <= 0) continue;
                        if (limits != null && limits.TryGetValue(pair.Key, out int limit))
                            remaining = Math.Min(remaining, limit);
                        ready["legacy:" + pair.Key] = (int)Math.Min(int.MaxValue, world + remaining);
                    }
                }
                ready[Migrated] = 1;
                initialized = true;
                beforePrune = deferredLegacy = null;
                Interlocked.Exchange(ref pending, 1);
                return true;
            }
        }

        internal bool TryGet(int colony, string key, out int tick)
        {
            tick = 0;
            if (colony <= 0 || string.IsNullOrEmpty(key))
                return false;
            lock (gate)
            {
                return ready != null && (ready.TryGetValue(ScopedKey(colony, key), out tick) ||
                    ready.TryGetValue("legacy:" + key, out tick));
            }
        }

        internal bool Record(int colony, string key, int tick)
        {
            if (colony <= 0 || string.IsNullOrEmpty(key) || tick <= 0)
                return false;
            lock (gate)
            {
                ready ??= new Dictionary<string, int>();
                string scoped = ScopedKey(colony, key);
                if (ready.TryGetValue(scoped, out int previous) && previous == tick)
                    return false;
                ready[scoped] = tick;
                Interlocked.Exchange(ref pending, 1);
                return true;
            }
        }

        public override void GameComponentTick()
        {
            // Publish from simulation tick, not inside the drop or a map worker.
            if (!Multiplayer.InSession || !Multiplayer.IsHost || Scribe.mode != LoadSaveMode.Inactive)
                return;
            if (!initialized && RequisitionCooldownSync.Installed) EnsureMigrated();
            if (Volatile.Read(ref pending) == 0) return;
            if (retryDelay-- > 0) return;
            retryDelay = 30;
            if (Interlocked.Exchange(ref pending, 0) != 0 && !Multiplayer.SendNow(this))
                Interlocked.Exchange(ref pending, 1);
        }
    }
}
