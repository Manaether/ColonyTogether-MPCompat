using System;
using System.Collections;
using System.Reflection;
using MPCompat_Spirits;
using Verse;

static class HomeChecks
{
    public static void Run(Assembly core, Action<bool, string> check)
    {
        var registryType = core.GetType("ColonyTogether.SettlementData", throwOnError: true);
        var rowType = core.GetType("ColonyTogether.SettlementRecord", throwOnError: true);
        var registry = Activator.CreateInstance(registryType);
        var sites = (IList)registryType.GetField("Sites").GetValue(registry);

        object Row(int id, int faction, int map, bool founded = true, bool pending = false, bool retired = false)
        {
            var row = Activator.CreateInstance(rowType);
            rowType.GetField("Id").SetValue(row, id);
            rowType.GetField("FactionId").SetValue(row, faction);
            rowType.GetField("MapId").SetValue(row, map);
            rowType.GetField("Founded").SetValue(row, founded);
            rowType.GetField("Pending").SetValue(row, pending);
            rowType.GetField("Retired").SetValue(row, retired);
            return row;
        }

        bool Resolve(params object[] entries)
        {
            sites.Clear();
            foreach (var row in entries) sites.Add(row);
            return ColonyHomes.TryFindSite(registry, 901, out int site, out int map) && site == 74 && map == 12;
        }

        var valid = Row(74, 901, 12);
        ColonyHomes.Bind(null);
        check(!Resolve(valid), "Unbound colony lookup refuses a matching row");
        ColonyHomes.Bind(core);
        check(!ColonyHomes.TryFindSite(null, 901, out _, out _), "Missing registry is refused");
        check(!Resolve(), "Inactive registry is refused");
        check(Resolve(valid), "An active founded colony resolves to its exact map");
        check(Resolve(Row(75, 902, 12), valid), "Another colony sharing the home does not override the exact faction");
        check(!Resolve(Row(75, 902, 12)), "Another faction's active colony does not match");
        check(!Resolve(Row(74, 901, -1, retired: true)), "Retired colony is refused");
        check(!Resolve(Row(74, 901, 12, pending: true)), "Pending colony is refused");
        check(!Resolve(Row(74, 901, 12, founded: false)), "Unfounded colony is refused");
        check(!Resolve(Row(74, 901, -1)), "Detached colony is refused");
        check(!Resolve(valid, Row(75, 901, 23)), "Ambiguous faction is refused");
        check(!Resolve(valid, Row(74, 902, 23)), "Duplicate colony ID is refused");
        check(!ColonyHomes.TryFindHome(Array.Empty<Map>(), 12, out _), "A registered map must be loaded");
        check(!ColonyHomes.TryFindHome(Array.Empty<Map>(), -1, out _), "An invalid map ID is refused");
    }
}
