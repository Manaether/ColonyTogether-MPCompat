using System;
using System.Collections.Generic;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    public sealed class LfsPortraitGroupsStore : GameComponent
    {
        private Dictionary<string, string> layouts = new Dictionary<string, string>();
        private List<string> layoutKeys;
        private List<string> layoutValues;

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
                PortraitGroupsSyncController.OnStoreLoaded(this);
            }
        }

        public bool TryGetLayout(string playerKey, out string payload)
        {
            if (string.IsNullOrEmpty(playerKey) || layouts == null)
            {
                payload = null;
                return false;
            }

            return layouts.TryGetValue(playerKey, out payload);
        }

        public void SetLayout(string playerKey, string payload)
        {
            if (string.IsNullOrEmpty(playerKey) || payload == null)
                return;

            layouts = layouts ?? new Dictionary<string, string>();
            if (!layouts.TryGetValue(playerKey, out string existing) || !string.Equals(existing, payload, StringComparison.Ordinal))
            {
                layouts[playerKey] = payload;
                if (Multiplayer.InSession && Multiplayer.IsHost)
                {
                    Multiplayer.SendNow(this);
                }
            }
        }
    }
}
