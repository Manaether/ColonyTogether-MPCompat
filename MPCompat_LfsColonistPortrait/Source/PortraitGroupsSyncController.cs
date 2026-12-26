using System;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    internal static class PortraitGroupsSyncController
    {
        private const int MaxPayloadLength = 16000;
        private const float ImmediateSaveCooldownSeconds = 0.4f;
        private const float TypingDebounceSeconds = 0.35f;
        private const float FallbackPollIntervalSeconds = 1.0f;
        private const float ResolveRetryIntervalSeconds = 1.0f;
        private const float MaxResolveRetrySeconds = 15.0f;
        private const float SaveRetryBackoffSeconds = 1.5f;
        private const int MaxSaveRetries = 3;

        private sealed class RuntimeState
        {
            public Game Game;
            public string LocalKey;
            public bool NeedsRestore;
            public bool ApplyingRestore;
            public bool HasLocalEdits;
            public string LocalDesiredPayload;
            public string LastAppliedSavedPayload;
            public string LastSavedPayload;
            public bool DirtySave;
            public float DirtySince;
            public float LastSaveSentAt;
            public bool SaveInFlight;
            public string InFlightPayload;
            public string QueuedSavePayload;
            public int RetryCount;
            public float NextRetrySaveAt;
            public bool PendingResolveRetry;
            public float ResolveRetryUntilAt;
            public float NextResolveRetryAt;
            public float NextFallbackCheckAt;
            public int LastLoggedUnresolved = -1;

            public void Reset(Game game, string localKey, bool needsRestore)
            {
                Game = game;
                LocalKey = localKey;
                NeedsRestore = needsRestore;
                ApplyingRestore = false;
                HasLocalEdits = false;
                LocalDesiredPayload = null;
                LastAppliedSavedPayload = null;
                LastSavedPayload = null;
                DirtySave = false;
                DirtySince = 0f;
                LastSaveSentAt = 0f;
                SaveInFlight = false;
                InFlightPayload = null;
                QueuedSavePayload = null;
                RetryCount = 0;
                NextRetrySaveAt = 0f;
                PendingResolveRetry = false;
                ResolveRetryUntilAt = 0f;
                NextResolveRetryAt = 0f;
                NextFallbackCheckAt = 0f;
                LastLoggedUnresolved = -1;
            }
        }

        private static readonly RuntimeState runtime = new RuntimeState();

        internal static void OnStoreLoaded(LfsPortraitGroupsStore store)
        {
            if (store == null || !Multiplayer.InSession || Multiplayer.IsHost)
                return;

            if (!runtime.HasLocalEdits)
            {
                runtime.NeedsRestore = true;
            }
        }

        internal static void OnColonistGroupsLoaded()
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return;

            runtime.NeedsRestore = true;
        }

        internal static void OnLocalMutation()
        {
            if (!PortraitGroupSerializer.IsReady || !Multiplayer.InSession || runtime.ApplyingRestore
                || Scribe.mode != LoadSaveMode.Inactive || Current.ProgramState != ProgramState.Playing)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            runtime.DirtySave = true;
            runtime.DirtySince = now;

            if (!runtime.NeedsRestore && !runtime.SaveInFlight && (now - runtime.LastSaveSentAt >= ImmediateSaveCooldownSeconds))
            {
                TryFlushDirtySave(now);
            }
        }

        internal static void OnRootPlayUpdate()
        {
            if (!PortraitGroupSerializer.IsReady || !Multiplayer.InSession
                || Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive)
            {
                return;
            }

            string localKey = Multiplayer.PlayerKey(Multiplayer.LocalPlayer);
            if (string.IsNullOrEmpty(localKey))
                return;

            if (Faction.OfPlayerSilentFail == null || Find.Maps == null || Find.Maps.Count == 0)
                return;

            Game game = Current.Game;
            object groups = PortraitGroupSerializer.GetCurrent();
            LfsPortraitGroupsStore store = LfsPortraitGroupsStore.CurrentStore;
            if (game == null || groups == null || store == null)
                return;

            EnsureSession(game, localKey);

            float now = Time.realtimeSinceStartup;

            // Client restore phase
            if (!Multiplayer.IsHost)
            {
                if (runtime.NeedsRestore && runtime.HasLocalEdits && !string.IsNullOrEmpty(runtime.LocalDesiredPayload))
                {
                    ApplyUnderScope(groups, runtime.LocalDesiredPayload, out _);
                    runtime.NeedsRestore = false;
                    return;
                }

                if (!runtime.HasLocalEdits)
                {
                    if (store.TryGetLayout(localKey, out string savedPayload) && !string.IsNullOrEmpty(savedPayload))
                    {
                        bool newSaved = !string.Equals(savedPayload, runtime.LastAppliedSavedPayload, StringComparison.Ordinal);
                        bool shouldRetry = runtime.PendingResolveRetry && now >= runtime.NextResolveRetryAt && now <= runtime.ResolveRetryUntilAt;
                        if (runtime.NeedsRestore || newSaved || shouldRetry)
                        {
                            ApplyUnderScope(groups, savedPayload, out int unresolved);
                            runtime.LastAppliedSavedPayload = savedPayload;
                            runtime.LastSavedPayload = savedPayload;
                            runtime.LocalDesiredPayload = PortraitGroupSerializer.Serialize(groups) ?? savedPayload;
                            runtime.NeedsRestore = false;

                            if (unresolved > 0)
                            {
                                if (!runtime.PendingResolveRetry)
                                {
                                    runtime.PendingResolveRetry = true;
                                    runtime.ResolveRetryUntilAt = now + MaxResolveRetrySeconds;
                                }
                                runtime.NextResolveRetryAt = now + ResolveRetryIntervalSeconds;
                            }
                            else
                            {
                                runtime.PendingResolveRetry = false;
                            }

                            if (runtime.LastLoggedUnresolved != unresolved)
                            {
                                Log.Message($"[MPCompat_LfsColonistPortrait] Restored portrait groups layout ({CountGroups(savedPayload)} group(s), {unresolved} unresolved pawn(s)).");
                                runtime.LastLoggedUnresolved = unresolved;
                            }
                            return;
                        }

                        if (runtime.PendingResolveRetry && now > runtime.ResolveRetryUntilAt)
                        {
                            runtime.PendingResolveRetry = false;
                        }
                    }
                    else if (runtime.NeedsRestore)
                    {
                        string current = PortraitGroupSerializer.Serialize(groups);
                        runtime.LastSavedPayload = current;
                        runtime.LocalDesiredPayload = current;
                        runtime.NeedsRestore = false;
                    }
                }
            }

            // Save retry phase (clients only)
            if (!Multiplayer.IsHost && !runtime.SaveInFlight && runtime.NextRetrySaveAt > 0f
                && now >= runtime.NextRetrySaveAt && !string.IsNullOrEmpty(runtime.LocalDesiredPayload))
            {
                runtime.NextRetrySaveAt = 0f;
                SendClientSave(runtime.LocalDesiredPayload, now);
            }

            // Dirty save flush phase (clients + listen-server host)
            if (runtime.DirtySave
                && (now - runtime.DirtySince >= TypingDebounceSeconds
                    || (!runtime.SaveInFlight && now - runtime.LastSaveSentAt >= ImmediateSaveCooldownSeconds)))
            {
                runtime.DirtySave = false;
                FlushCurrentLayout(groups, store, localKey, now);
            }

            // Fallback safety poll
            if (!runtime.NeedsRestore && !runtime.ApplyingRestore && !runtime.SaveInFlight && now >= runtime.NextFallbackCheckAt)
            {
                runtime.NextFallbackCheckAt = now + FallbackPollIntervalSeconds;
                string current = PortraitGroupSerializer.Serialize(groups);
                string baseline = runtime.LocalDesiredPayload ?? runtime.LastSavedPayload;
                if (baseline == null)
                {
                    runtime.LastSavedPayload = current;
                    runtime.LocalDesiredPayload = current;
                }
                else if (current != null && !string.Equals(current, baseline, StringComparison.Ordinal))
                {
                    FlushCurrentLayout(groups, store, localKey, now);
                }
            }
        }

        private static void EnsureSession(Game game, string localKey)
        {
            if (!ReferenceEquals(runtime.Game, game) || !string.Equals(runtime.LocalKey, localKey, StringComparison.Ordinal))
            {
                runtime.Reset(game, localKey, !Multiplayer.IsHost);
            }
        }

        private static void TryFlushDirtySave(float now)
        {
            string localKey = Multiplayer.PlayerKey(Multiplayer.LocalPlayer);
            if (string.IsNullOrEmpty(localKey))
                return;

            if (Faction.OfPlayerSilentFail == null || Find.Maps == null || Find.Maps.Count == 0)
                return;

            Game game = Current.Game;
            object groups = PortraitGroupSerializer.GetCurrent();
            LfsPortraitGroupsStore store = LfsPortraitGroupsStore.CurrentStore;
            if (game == null || groups == null || store == null)
                return;

            EnsureSession(game, localKey);
            if (runtime.NeedsRestore)
                return;

            runtime.DirtySave = false;
            FlushCurrentLayout(groups, store, localKey, now);
        }

        private static void ApplyUnderScope(object groups, string payload, out int unresolved)
        {
            unresolved = 0;
            runtime.ApplyingRestore = true;
            try
            {
                using (Multiplayer.LocalScope())
                {
                    PortraitGroupSerializer.Apply(groups, payload, out unresolved);
                }
            }
            finally
            {
                runtime.ApplyingRestore = false;
            }
        }

        private static void FlushCurrentLayout(object groups, LfsPortraitGroupsStore store, string localKey, float now)
        {
            string currentPayload = PortraitGroupSerializer.Serialize(groups);
            if (string.IsNullOrEmpty(currentPayload))
                return;

            if (string.Equals(currentPayload, runtime.LastSavedPayload, StringComparison.Ordinal) && !runtime.SaveInFlight)
                return;

            runtime.LocalDesiredPayload = currentPayload;
            runtime.HasLocalEdits = true;
            runtime.PendingResolveRetry = false;
            runtime.RetryCount = 0;
            runtime.NextRetrySaveAt = 0f;

            if (Multiplayer.IsHost)
            {
                store.SetLayout(localKey, currentPayload);
                runtime.LastSavedPayload = currentPayload;
                runtime.LastSaveSentAt = now;
            }
            else
            {
                QueueClientSave(currentPayload, now);
            }
        }

        private static void QueueClientSave(string payload, float now)
        {
            if (payload.Length > MaxPayloadLength)
            {
                Log.WarningOnce(
                    "[MPCompat_LfsColonistPortrait] Portrait groups layout exceeds action size limit and was not saved to host.",
                    0x4C465001);
                return;
            }

            if (runtime.SaveInFlight)
            {
                runtime.QueuedSavePayload = payload;
                return;
            }

            SendClientSave(payload, now);
        }

        private static void SendClientSave(string payload, float now)
        {
            Game sentGame = runtime.Game;
            string sentKey = runtime.LocalKey;

            runtime.SaveInFlight = true;
            runtime.InFlightPayload = payload;
            runtime.QueuedSavePayload = null;
            runtime.LastSaveSentAt = now;

            Startup.RequestSavePortraitGroups(
                payload,
                (status, reason) => OnSaveCompleted(sentGame, sentKey, payload, status, reason));
        }

        private static void OnSaveCompleted(Game sentGame, string sentKey, string sentPayload, ActionStatus status, string reason)
        {
            if (!ReferenceEquals(runtime.Game, sentGame) || !string.Equals(runtime.LocalKey, sentKey, StringComparison.Ordinal))
                return;

            runtime.SaveInFlight = false;
            runtime.InFlightPayload = null;

            if (status == ActionStatus.Completed)
            {
                runtime.LastSavedPayload = sentPayload;
                runtime.RetryCount = 0;
                runtime.NextRetrySaveAt = 0f;
            }
            else
            {
                Log.Warning($"[MPCompat_LfsColonistPortrait] Failed to save portrait groups to host ({status}): {reason ?? "no reason"}");

                bool permanentRefusal = !string.IsNullOrEmpty(reason)
                    && (reason.IndexOf("Spectators", StringComparison.OrdinalIgnoreCase) >= 0
                        || reason.IndexOf("Invalid portrait groups payload", StringComparison.OrdinalIgnoreCase) >= 0);

                bool retryable = !permanentRefusal && (status == ActionStatus.Rejected || status == ActionStatus.Uncertain);
                if (retryable && runtime.QueuedSavePayload == null && runtime.RetryCount < MaxSaveRetries)
                {
                    runtime.RetryCount++;
                    runtime.NextRetrySaveAt = Time.realtimeSinceStartup + SaveRetryBackoffSeconds;
                }
            }

            if (runtime.QueuedSavePayload != null)
            {
                string next = runtime.QueuedSavePayload;
                runtime.QueuedSavePayload = null;
                SendClientSave(next, Time.realtimeSinceStartup);
            }
        }

        private static int CountGroups(string payload)
        {
            if (string.IsNullOrEmpty(payload))
                return 0;

            int count = 0;
            int idx = 0;
            while (idx < payload.Length)
            {
                int next = payload.IndexOf('\n', idx);
                if (next < 0)
                    next = payload.Length;

                if (next - idx >= 2 && payload[idx] == 'G' && payload[idx + 1] == '|')
                    count++;

                idx = next + 1;
            }
            return count;
        }
    }
}
