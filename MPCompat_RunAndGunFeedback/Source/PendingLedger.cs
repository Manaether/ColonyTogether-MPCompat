using System;
using System.Collections.Generic;
using System.Linq;

namespace MPCompat_RunAndGunFeedback
{
    // Commands read the real pawn state; only the UI uses this bounded, process-local ledger.
    internal sealed class PendingLedger
    {
        internal const long TimeoutMs = 5000L;
        internal sealed class Entry
        {
            internal readonly int PawnId;
            internal readonly bool Desired;
            internal readonly long ExpiresAt;
            internal bool Acknowledged;
            internal Entry(int pawnId, bool desired, long now)
            {
                PawnId = pawnId;
                Desired = desired;
                ExpiresAt = now + TimeoutMs;
            }
        }

        private readonly object gate = new object();
        private readonly Dictionary<int, Entry> pending = new Dictionary<int, Entry>();
        private object game;
        private int player, colony;
        internal int Count { get { lock (gate) return pending.Count; } }

        internal void Scope(object currentGame, int currentPlayer, bool client, long now, int currentColony)
        {
            lock (gate)
            {
                if (!client || currentGame == null || !ReferenceEquals(game, currentGame) || player != currentPlayer || colony != currentColony)
                {
                    pending.Clear();
                    game = client ? currentGame : null;
                    player = currentPlayer;
                    colony = currentColony;
                }
                foreach (var id in pending.Where(kv => now >= kv.Value.ExpiresAt).Select(kv => kv.Key).ToArray())
                    pending.Remove(id);
            }
        }

        // If a checkbox already has an outstanding request, suppress another toggle.
        // The capacity guard is defensive, and no gameplay state is changed.
        internal Entry Begin(int pawnId, bool desired, long now)
        {
            lock (gate)
            {
                if (game == null || pending.ContainsKey(pawnId) || pending.Count >= 512)
                    return null;
                var entry = new Entry(pawnId, desired, now);
                pending.Add(pawnId, entry);
                return entry;
            }
        }

        internal bool? Shown(int pawnId, bool actual)
        {
            lock (gate)
            {
                if (!pending.TryGetValue(pawnId, out var entry)) return null;
                // Receipt may precede the replicated component update, so wait for both.
                if (entry.Acknowledged && actual == entry.Desired)
                {
                    pending.Remove(pawnId);
                    return null;
                }
                return entry.Desired;
            }
        }

        internal void Finish(Entry entry, bool completed)
        {
            lock (gate)
            {
                if (!pending.TryGetValue(entry.PawnId, out var current) || !ReferenceEquals(current, entry))
                    return; // callback from an expired/replaced game or request
                if (completed) current.Acknowledged = true;
                else pending.Remove(entry.PawnId);
            }
        }
    }
}
