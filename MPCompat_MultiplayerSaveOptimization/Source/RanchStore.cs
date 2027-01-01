using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace MPCompat_MultiplayerSaveOptimization;

internal static class RanchStore
{
    private static FieldInfo mapId, group, configs, ranch, partitions;

    internal static void Bind(Assembly ct)
    {
        Type TypeOf(string name) => ct.GetType("ColonyTogether." + name, true);
        FieldInfo Field(Type owner, string name, Type expected)
        {
            var field = owner.GetField(name);
            if (field == null || field.FieldType != expected)
                throw new MissingFieldException(owner.FullName, name);
            return field;
        }
        var part = TypeOf("RanchPartition");
        var data = TypeOf("RanchData");
        mapId = Field(part, "MapId", typeof(int));
        group = Field(part, "Group", typeof(int));
        configs = Field(part, "Configs", typeof(List<AutoSlaughterConfig>));
        ranch = Field(TypeOf("MultiplayerGameComponent"), "Ranch", data);
        partitions = Field(data, "Partitions", typeof(List<>).MakeGenericType(part));
    }

    internal static IList Rows(object component) =>
        component != null && ranch.GetValue(component) is { } data ? (IList)partitions.GetValue(data) : null;

    // Compare the actual fields written by AutoSlaughterConfig.ExposeData. AnyLimit
    // is a gameplay predicate and does not describe the serialized defaults.
    private static bool Defaults(List<AutoSlaughterConfig> settings)
    {
        if (settings == null || settings.Count == 0) return false;
        foreach (var c in settings)
            if (c == null || c.GetType() != typeof(AutoSlaughterConfig) || c.animal == null ||
                c.maxTotal != -1 || c.maxMales != -1 || c.maxFemales != -1 ||
                c.maxMalesYoung != -1 || c.maxFemalesYoung != -1 ||
                c.allowSlaughterPregnant || c.allowSlaughterBonded) return false;
        return true;
    }

    // CT aliases manager.configs into each partition. Never replace the list or
    // edit the configs of a retained map, even if it currently has no limits.
    internal static int Compact(IList rows, int[] active, int next, int? removed = null)
    {
        if (rows == null || rows.Count == 0 || active == null || active.Length == 0 || next <= 0) return 0;
        var current = new HashSet<int>();
        foreach (int id in active)
            if (id < 0 || id >= next || !current.Add(id)) return 0;

        var drop = new List<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null) continue;
            int id = (int)mapId.GetValue(row);
            if (id < 0 || id >= next || current.Contains(id) || (removed.HasValue && removed != id) ||
                (int)group.GetValue(row) <= 0) continue;
            if (Defaults((List<AutoSlaughterConfig>)configs.GetValue(row))) drop.Add(i);
        }
        for (int i = drop.Count - 1; i >= 0; i--) rows.RemoveAt(drop[i]);
        return drop.Count;
    }
}
