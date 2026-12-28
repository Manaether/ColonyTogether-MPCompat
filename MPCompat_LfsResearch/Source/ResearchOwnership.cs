using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsResearch
{
    // CT 0.63 persists this independently of the player in slot zero. On a
    // dedicated server there may never be a settlement assigned to that slot.
    internal static class ResearchOwnership
    {
        private static readonly Type bankType = AccessTools.TypeByName("ColonyTogether.ColonyResearchGame");
        private static readonly FieldInfo owner = Field(bankType, "PrimaryFaction");
        private static readonly FieldInfo primary = Field(bankType, "Primary");
        private static readonly FieldInfo separate = Field(bankType, "Separate");
        private static readonly FieldInfo colonies = Field(bankType, "Colonies");
        private static readonly MethodInfo dataGetter = AccessTools.PropertyGetter("ColonyTogether.OwnershipContext:Data");
        private static readonly FieldInfo members = Field(dataGetter?.ReturnType, "Members");
        private static readonly FieldInfo sites = Field(dataGetter?.ReturnType, "Sites");
        private static readonly Type siteType = AccessTools.TypeByName("ColonyTogether.SettlementRecord");
        private static readonly FieldInfo siteId = Field(siteType, "Id");
        private static readonly FieldInfo factionId = Field(siteType, "FactionId");
        private static readonly FieldInfo retired = Field(siteType, "Retired");
        private static readonly FieldInfo pending = Field(siteType, "Pending");

        private static FieldInfo Field(Type type, string name) =>
            type == null ? null : AccessTools.DeclaredField(type, name);

        internal static object Bank() => bankType == null ? null : Current.Game?.GetComponent(bankType);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object Data() => dataGetter?.Invoke(null, null);

        internal static int PrimaryId(object bank) =>
            bank != null && owner?.GetValue(bank) is int id ? id : -1;

        // CT can return its primary manager when a guest's entry is still loading.
        // Never apply guest queue work to that fallback.
        internal static bool MatchesManager(Faction faction)
        {
            if (faction?.def?.isPlayer != true || Faction.OfPlayerSilentFail != faction) return false;
            object bank = Bank();
            if (bank == null || primary?.GetValue(bank) is not ResearchManager main ||
                separate?.GetValue(bank) is not bool split) return false;
            var current = Current.Game?.researchManager;
            if (!split || faction.loadID == PrimaryId(bank)) return ReferenceEquals(current, main);
            return colonies?.GetValue(bank) is Dictionary<int, ResearchManager> others &&
                others.TryGetValue(faction.loadID, out var own) && own != null &&
                !ReferenceEquals(own, main) && ReferenceEquals(current, own);
        }

        internal static bool Assigned(MpPlayer caller, Faction faction)
        {
            object data = Data();
            if (data == null || sites?.GetValue(data) is not IList all) return false;
            if (all.Count == 0) return caller.Colony == 0;
            if (caller.Colony <= 0 || members?.GetValue(data) is not Dictionary<int, int> groups ||
                !groups.TryGetValue(caller.Slot, out int group) || group != caller.Colony) return false;
            bool matched = false;
            foreach (object site in all)
            {
                if (!Equals(siteId?.GetValue(site), group)) continue;
                if (matched || pending?.GetValue(site) is not false || retired?.GetValue(site) is not false ||
                    !Equals(factionId?.GetValue(site), faction.loadID)) return false;
                matched = true;
            }
            return matched;
        }
    }
}
