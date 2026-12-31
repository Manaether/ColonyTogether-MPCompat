using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsHistory
{
    internal static class GraphViews
    {
        private static Func<Faction> readSeat;
        private static Func<Faction> readHost;
        private static FieldInfo nativeGroups, nativeOwner, colonies, groups, selected;
        private static Action forgetMarks;
        private static int lastSeat = -1;
        private static readonly System.WeakReference<Game> lastGame = new(null);
        private static int generation;
        private static readonly List<HistoryAutoRecorderGroup> empty = new List<HistoryAutoRecorderGroup>();

        internal static int ScreenId => readSeat?.Invoke()?.loadID ?? -1;

        internal static int Install(Harmony harmony, Type page)
        {
            if (page == null)
                return 0;

            var ct = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ColonyTogether.Prototype");
            Type factions = ct?.GetType("ColonyTogether.ColonyFactions");
            Type data = ct?.GetType("ColonyTogether.ColonyHistoryGraphGame");
            Type set = ct?.GetType("ColonyTogether.ColonyGraphSet");
            Type chart = page.Assembly.GetType("UIRethemed.History.GraphChart");
            if (factions == null || data == null || set == null || chart == null)
                return 0;

            readSeat = AccessTools.PropertyGetter(factions, "ScreenOwn")?.CreateDelegate<Func<Faction>>();
            readHost = AccessTools.PropertyGetter(factions, "HostColony")?.CreateDelegate<Func<Faction>>();
            nativeGroups = AccessTools.Field(typeof(History), "autoRecorderGroups");
            nativeOwner = AccessTools.Field(data, "NativeOwner");
            colonies = AccessTools.Field(data, "Colonies");
            groups = AccessTools.Field(set, "Groups");
            selected = AccessTools.Field(page, "group");
            forgetMarks = AccessTools.Method(chart, "Forget").CreateDelegate<Action>();

            var transpiler = new HarmonyMethod(typeof(GraphViews), nameof(ReplaceGroups));
            harmony.Patch(AccessTools.Method(page, "AllGroups"), transpiler: transpiler,
                postfix: new HarmonyMethod(typeof(GraphViews), nameof(Rebind)));
            harmony.Patch(AccessTools.Method(page, "WealthDaysAgo"), transpiler: transpiler);
            harmony.Patch(AccessTools.Method(chart, "Key"), postfix: new HarmonyMethod(typeof(GraphViews), nameof(ChartKey)));
            return 3 + ColonyGraphRecords.Install(harmony, page.Assembly);
        }

        private static IEnumerable<CodeInstruction> ReplaceGroups(IEnumerable<CodeInstruction> instructions)
        {
            return instructions.MethodReplacer(AccessTools.Method(typeof(History), nameof(History.Groups)),
                AccessTools.Method(typeof(GraphViews), nameof(ForScreen)));
        }

        // A dedicated server may never have a native owner. CT 0.64 still records
        // keyed sets there, although its Groups postfix only selects them for NativeOwner >= 0.
        private static List<HistoryAutoRecorderGroup> ForScreen(History history)
        {
            if (!Multiplayer.InSession)
                return history.Groups();

            int seat = ScreenId;
            var data = Current.Game?.components?.Find(c => c != null && c.GetType() == colonies?.DeclaringType);
            if (seat < 0 || data == null || nativeOwner == null || groups == null)
                return empty;

            int owner = (int)nativeOwner.GetValue(data);
            var sets = colonies.GetValue(data) as IDictionary;
            if (seat != owner && sets?[seat] is object set)
                return groups.GetValue(set) as List<HistoryAutoRecorderGroup> ?? empty;

            // With a single shared colony CT has not started multi-colony recording.
            if (seat == owner || (owner < 0 && sets?.Count == 0 && readHost?.Invoke()?.loadID == seat))
                return nativeGroups?.GetValue(history) as List<HistoryAutoRecorderGroup> ?? empty;
            return empty;
        }

        private static void Rebind(List<HistoryAutoRecorderGroup> __result)
        {
            if (!Multiplayer.InSession)
                return;

            int seat = ScreenId;
            var old = selected.GetValue(null) as HistoryAutoRecorderGroup;
            bool changed = !lastGame.TryGetTarget(out var previous) || Current.Game != previous || seat != lastSeat;
            if (changed)
            {
                lastSeat = seat;
                lastGame.SetTarget(Current.Game);
                forgetMarks();
            }

            // Follow() matches defs by reference and keeps the old selection on a miss.
            // New LFS graphs create new defs on replication, so rebind by defName.
            if (changed || old == null || !__result.Contains(old))
            {
                var next = __result.Find(g => old != null && g.def.defName == old.def.defName)
                    ?? __result.Find(g => !g.def.devModeOnly);
                selected.SetValue(null, next);
                if (changed || old != next)
                    generation++;
            }
        }

        private static void ChartKey(ref int __result)
        {
            // LFS only hashes line lengths, scale and defs. Two colonies can match all three.
            if (Multiplayer.InSession)
                __result = unchecked(__result * 31 + generation);
        }
    }
}
