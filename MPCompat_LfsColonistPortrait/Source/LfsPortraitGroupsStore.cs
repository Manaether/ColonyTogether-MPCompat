using System;
using System.Collections.Generic;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    public sealed class LfsPortraitGroupsStore : GameComponent
    {
        private const float PollIntervalSeconds = 0.35f;
        private const float RetryResolveIntervalSeconds = 1.0f;
        private const float MaxResolveRetrySeconds = 12.0f;
        private const int MaxPayloadLength = 16000;

        private Dictionary<string, string> layouts = new Dictionary<string, string>();
        private List<string> layoutKeys;
        private List<string> layoutValues;

        private float nextPollAt;
        private string lastObservedPayload;
        private string lastAppliedSavedPayload;
        private bool userEditedLocally;
        private bool pendingResolveRetry;
        private float retryUntilAt;
        private float nextRetryAt;
        private bool saveInFlight;
        private string queuedSavePayload;

        public LfsPortraitGroupsStore(Game game)
        {
        }

        public static LfsPortraitGroupsStore CurrentStore => Current.Game?.GetComponent<LfsPortraitGroupsStore>();

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref layouts, "layouts", LookMode.Value, LookMode.Value, ref layoutKeys, ref layoutValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                layouts = layouts ?? new Dictionary<string, string>();
                nextPollAt = 0f;
            }
        }

        public void SetLayout(string playerKey, string payload)
        {
            if (string.IsNullOrEmpty(playerKey) || payload == null)
                return;

            if (!layouts.TryGetValue(playerKey, out string existing) || !string.Equals(existing, payload, StringComparison.Ordinal))
            {
                layouts[playerKey] = payload;
                if (Multiplayer.InSession && Multiplayer.IsHost)
                {
                    Multiplayer.SendNow(this);
                }
            }
        }

        public override void GameComponentUpdate()
        {
            if (!PortraitGroupSerializer.IsReady || !Multiplayer.InSession)
                return;

            float now = Time.realtimeSinceStartup;
            if (now < nextPollAt)
                return;
            nextPollAt = now + PollIntervalSeconds;

            string localKey = Multiplayer.PlayerKey(Multiplayer.LocalPlayer);
            if (string.IsNullOrEmpty(localKey))
                return;

            object groups = PortraitGroupSerializer.GetCurrent();
            if (groups == null)
                return;

            if (Faction.OfPlayerSilentFail == null || Find.Maps == null || Find.Maps.Count == 0)
                return;

            // 1. Restore phase (clients only, before any local edits in this session)
            if (!Multiplayer.IsHost && !userEditedLocally)
            {
                if (layouts.TryGetValue(localKey, out string savedPayload) && !string.IsNullOrEmpty(savedPayload))
                {
                    bool newSaved = !string.Equals(savedPayload, lastAppliedSavedPayload, StringComparison.Ordinal);
                    bool shouldRetry = pendingResolveRetry && now >= nextRetryAt && now <= retryUntilAt;
                    if (newSaved || shouldRetry)
                    {
                        using (Multiplayer.LocalScope())
                        {
                            PortraitGroupSerializer.Apply(groups, savedPayload, out int unresolved);
                            lastAppliedSavedPayload = savedPayload;
                            lastObservedPayload = PortraitGroupSerializer.Serialize(groups);

                            if (unresolved > 0)
                            {
                                if (!pendingResolveRetry)
                                {
                                    pendingResolveRetry = true;
                                    retryUntilAt = now + MaxResolveRetrySeconds;
                                }
                                nextRetryAt = now + RetryResolveIntervalSeconds;
                            }
                            else
                            {
                                pendingResolveRetry = false;
                            }
                        }
                        return;
                    }
                }

                if (pendingResolveRetry && now > retryUntilAt)
                {
                    pendingResolveRetry = false;
                }
            }

            // 2. Change detection & save phase (both clients and listen-server host)
            string currentPayload = PortraitGroupSerializer.Serialize(groups);
            if (currentPayload == null)
                return;

            if (lastObservedPayload == null)
            {
                lastObservedPayload = currentPayload;
                return;
            }

            if (!string.Equals(currentPayload, lastObservedPayload, StringComparison.Ordinal))
            {
                lastObservedPayload = currentPayload;
                userEditedLocally = true;
                pendingResolveRetry = false;

                if (Multiplayer.IsHost)
                {
                    SetLayout(localKey, currentPayload);
                }
                else
                {
                    QueueClientSave(currentPayload);
                }
            }
        }

        private void QueueClientSave(string payload)
        {
            if (payload.Length > MaxPayloadLength)
            {
                Log.WarningOnce(
                    "[MPCompat_LfsColonistPortrait] Portrait groups layout exceeds action size limit and was not saved to host.",
                    0x4C465001);
                return;
            }

            if (saveInFlight)
            {
                queuedSavePayload = payload;
                return;
            }

            saveInFlight = true;
            queuedSavePayload = null;
            Startup.RequestSavePortraitGroups(payload, OnSaveCompleted);
        }

        private void OnSaveCompleted(bool succeeded, string reason)
        {
            saveInFlight = false;
            if (!succeeded && !string.IsNullOrEmpty(reason))
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] Failed to save portrait groups to host: " + reason);
            }

            if (queuedSavePayload != null)
            {
                string next = queuedSavePayload;
                queuedSavePayload = null;
                QueueClientSave(next);
            }
        }
    }
}
