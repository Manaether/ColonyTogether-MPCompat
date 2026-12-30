using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ColonyCleanup;
using RimWorld;
using Verse;

internal static class DiplomacyChecks
{
    private static object fixtureData;

    private static bool FixtureRules(ref object __result)
    {
        __result = fixtureData;
        return false;
    }

    internal static void Run(Assembly core, Action<bool, string> check)
    {
        Type Ct(string name) => core.GetType("ColonyTogether." + name, throwOnError: true);

        var data = Activator.CreateInstance(Ct("SettlementData"), nonPublic: true);
        var sites = (IList)Ct("SettlementData").GetField("Sites").GetValue(data);
        var recordType = sites.GetType().GetGenericArguments()[0];

        void AddSite(int id, int factionId, bool retired)
        {
            var site = Activator.CreateInstance(recordType);
            recordType.GetField("Id").SetValue(site, id);
            recordType.GetField("FactionId").SetValue(site, factionId);
            recordType.GetField("Retired").SetValue(site, retired);
            sites.Add(site);
        }

        AddSite(1, 21, false);
        AddSite(2, 22, true);
        AddSite(3, 23, false);
        var war = Ct("ColonyWar");
        var steps = AccessTools.Method(war, "Steps");
        var order = AccessTools.Method(war, "Order");
        var draw = AccessTools.DeclaredMethod(Ct("DiplomacyWindow"), "Draw");
        var harmony = new Harmony("mpcompat.colonycleanup.diplomacy.probe");
        fixtureData = data;

        try
        {
            harmony.Patch(AccessTools.PropertyGetter(Ct("OwnershipContext"), "Rules"),
                prefix: new HarmonyMethod(typeof(DiplomacyChecks), nameof(FixtureRules)));
            Diplomacy.Install(harmony, core);
            bool Patched(MethodBase method) => Harmony.GetPatchInfo(method)?.Owners.Contains(harmony.Id) == true;
            check(Patched(draw) && Patched(steps) && Patched(order), "patches installed at diplomacy window, gizmo choices and host order");
            check(!((IEnumerable)steps.Invoke(null, new[] { data, (object)1, 2 })).GetEnumerator().MoveNext(),
                "retired colony has no diplomatic gizmo choices");

            var cmdType = Ct("Command");
            var command = RuntimeHelpers.GetUninitializedObject(cmdType);
            cmdType.GetProperty("X").SetValue(command, 2);
            Exception refusal = null;
            try
            {
                order.Invoke(null, new[] { data, (object)1, command });
            }
            catch (TargetInvocationException error)
            {
                refusal = error.InnerException;
            }
            check(refusal?.GetType().Name == "PlayerTextException", "host rejects a stale diplomatic order with a player-facing error");

            var siteFilter = AccessTools.Method(typeof(Diplomacy), "ActiveSites").MakeGenericMethod(recordType);
            var activeSites = (IList)siteFilter.Invoke(null, new object[] { sites });
            check(activeSites.Count == 2 && ReferenceEquals(activeSites[0], sites[0]) &&
                ReferenceEquals(activeSites[1], sites[2]), "CT row filter keeps active colonies in their original order");

            Faction FactionWithId(int id)
            {
                var faction = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
                faction.loadID = id;
                faction.def = new FactionDef();
                return faction;
            }

            var retired = FactionWithId(22);
            var active = FactionWithId(23);
            var npc = FactionWithId(24);
            var factions = new[] { retired, active, npc };
            var factionFilter = AccessTools.Method(typeof(Diplomacy), "ActiveFactions");
            var visible = (IEnumerable<Faction>)factionFilter.Invoke(null, new object[] { factions });
            check(visible.SequenceEqual(new[] { active, npc }), "vanilla faction filter preserves active colonies and NPC factions");

            var lfs = AccessTools.TypeByName("UIRethemed.Factions.FactionData");
            if (lfs != null)
            {
                var listed = AccessTools.Method(lfs, "Listed");
                check(Patched(listed), "LFS faction listing has a scoped filter");
                check(!(bool)listed.Invoke(null, new object[] { retired }) &&
                    (bool)listed.Invoke(null, new object[] { active }) &&
                    (bool)listed.Invoke(null, new object[] { npc }), "LFS hides only the retired colony");
            }

            AddSite(4, 22, false);
            var shared = (IEnumerable<Faction>)factionFilter.Invoke(null, new object[] { factions });
            check(shared.SequenceEqual(factions), "a faction with a second active site stays visible");
            sites.RemoveAt(3);

            ProbeSession.Active = false;
            check(ReferenceEquals(sites, siteFilter.Invoke(null, new object[] { sites })) &&
                ReferenceEquals(factions, factionFilter.Invoke(null, new object[] { factions })),
                "diplomacy filters leave inactive sessions untouched");
            ProbeSession.Active = true;

            check(Patched(AccessTools.Method(typeof(FactionUIUtility), "DoWindowContents")) &&
                Patched(AccessTools.Method(typeof(FactionUIUtility), "DrawFactionRow")),
                "vanilla faction rows and relationship icons have scoped filters");
            check(sites.Count == 3 && (bool)recordType.GetField("Retired").GetValue(sites[1]),
                "diplomacy filtering preserves the CT settlement records");
        }
        finally
        {
            fixtureData = null;
            harmony.UnpatchAll(harmony.Id);
        }
    }
}
