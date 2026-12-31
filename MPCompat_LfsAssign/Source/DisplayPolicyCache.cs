using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;

namespace MPCompat_LfsAssign
{
    // ColonyTogether can edit Settings in place, including existing keys. Check
    // values as well as policy identity and template links before reusing rows.
    internal sealed class DisplayPolicyCache
    {
        private readonly WeakReference<object> game;
        private readonly int colony;
        private readonly Policy currentDefault;
        private readonly (Policy Item, int Id, string OwnerKey, int Owner)[] entries;
        private readonly KeyValuePair<(int, string, int), int>[] templates;
        internal IReadOnlyList<Policy> Rows { get; }

        internal DisplayPolicyCache(IReadOnlyList<Policy> source, string kind, int colony,
            Policy currentDefault, PolicyBridge.DisplayState state, IReadOnlyList<Policy> rows)
        {
            game = new WeakReference<object>(state.Game);
            this.colony = colony;
            this.currentDefault = currentDefault;
            Rows = rows;
            entries = new (Policy, int, string, int)[source.Count];
            for (int i = 0; i < entries.Length; i++)
            {
                Policy policy = source[i];
                if (policy == null) continue;
                string key = "policy-" + kind + ":0:" + policy.id.ToString(CultureInfo.CurrentCulture);
                entries[i] = (policy, policy.id, key, state.Settings.GetValueOrDefault(key));
            }
            templates = new KeyValuePair<(int, string, int), int>[state.Templates.Count];
            int templateIndex = 0;
            foreach (var template in state.Templates)
                templates[templateIndex++] = template;
        }

        internal bool Matches(IReadOnlyList<Policy> source, int acting, Policy usual, PolicyBridge.DisplayState state)
        {
            if (!game.TryGetTarget(out object previous) || !ReferenceEquals(state.Game, previous) ||
                colony != acting || !ReferenceEquals(currentDefault, usual) || entries.Length != source.Count ||
                templates.Length != state.Templates.Count)
                return false;

            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (!ReferenceEquals(entry.Item, source[i]) || (entry.Item != null &&
                    (entry.Item.id != entry.Id || state.Settings.GetValueOrDefault(entry.OwnerKey) != entry.Owner)))
                    return false;
            }

            // Compare entries to detect same-size edits as well as added or removed links.
            int templateIndex = 0;
            foreach (var template in state.Templates)
            {
                var previousTemplate = templates[templateIndex++];
                if (template.Key != previousTemplate.Key || template.Value != previousTemplate.Value)
                    return false;
            }
            return true;
        }
    }
}
