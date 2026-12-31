using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsHistory
{
    // LFS only stores aggregate daily lines. Keep new lines in separate instances
    // of its own record classes so LFS still owns serialization, tooltips and colors.
    internal sealed class ColonyGraphRecords : IExposable
    {
        private static Type ideologyType, relationsType;
        private static MethodInfo count;
        [ThreadStatic] private static Faction sampling;

        private int owner = -1;
        private GameComponent ideology;
        private GameComponent relations;
        internal int Owner => owner;

        public ColonyGraphRecords() { }

        internal ColonyGraphRecords(int owner)
        {
            this.owner = owner;
            ideology = (GameComponent)Activator.CreateInstance(ideologyType, Current.Game);
            relations = (GameComponent)Activator.CreateInstance(relationsType, Current.Game);
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref owner, "owner", -1);
            Scribe_Deep.Look(ref ideology, "ideology", Current.Game);
            Scribe_Deep.Look(ref relations, "relations", Current.Game);
        }

        internal static int Install(Harmony harmony, Assembly lfs)
        {
            Type ownGraph = lfs.GetType("UIRethemed.History.OwnGraph");
            ideologyType = lfs.GetType("UIRethemed.History.IdeoligionRecord");
            relationsType = lfs.GetType("UIRethemed.History.RelationsRecord");
            if (ownGraph == null || ideologyType == null || relationsType == null)
                return 0;

            count = AccessTools.Method(ownGraph, "Count", Type.EmptyTypes);
            harmony.Patch(AccessTools.PropertyGetter(ownGraph, "All"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(ColonyGraphRecords), nameof(ForScreen))
                    .MakeGenericMethod(ownGraph)));
            harmony.Patch(AccessTools.Method(ideologyType, "CountInto"),
                transpiler: new HarmonyMethod(typeof(ColonyGraphRecords), nameof(FilterPopulation)));
            harmony.Patch(count, prefix: new HarmonyMethod(typeof(ColonyGraphRecords), nameof(CountScoped)));
            return 3;
        }

        private static bool ForScreen<T>(ref IEnumerable<T> __result) where T : GameComponent
        {
            if (!Multiplayer.InSession)
                return true;

            var row = LfsHistoryColonyData.CurrentStore?.GraphsFor(GraphViews.ScreenId, false);
            __result = row?.ideology is T faith && row.relations is T diplomacy
                ? new[] { faith, diplomacy }
                : Array.Empty<T>();
            return false;
        }

        private static bool CountScoped() => sampling != null || !Multiplayer.InSession;

        private static IEnumerable<CodeInstruction> FilterPopulation(IEnumerable<CodeInstruction> instructions)
        {
            return instructions.MethodReplacer(
                AccessTools.PropertyGetter(typeof(PawnsFinder), nameof(PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive)),
                AccessTools.Method(typeof(ColonyGraphRecords), nameof(Population)));
        }

        private static List<Pawn> Population()
        {
            var all = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive;
            return sampling == null ? all : all.FindAll(p =>
                (p.IsPrisoner ? p.HostFaction : p.Faction) == sampling);
        }

        internal static void Record(LfsHistoryColonyData store)
        {
            if (count == null || !Multiplayer.InSession || !Multiplayer.IsHost || Find.FactionManager == null)
                return;

            foreach (var faction in Find.FactionManager.AllFactionsListForReading)
            {
                if (faction?.def?.isPlayer != true || faction.loadID < 0 || faction.deactivated)
                    continue;

                using (Multiplayer.ColonyScope(faction))
                {
                    if (Faction.OfPlayerSilentFail != faction)
                        continue;

                    var row = store.GraphsFor(faction.loadID, true);
                    sampling = faction;
                    try
                    {
                        count.Invoke(row.ideology, null);
                        count.Invoke(row.relations, null);
                    }
                    finally
                    {
                        sampling = null;
                    }
                }
            }

            Multiplayer.SendNow(store);
        }
    }
}
