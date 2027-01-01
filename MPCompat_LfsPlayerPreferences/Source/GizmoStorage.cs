using System;
using System.Collections.Generic;
using System.Globalization;

namespace MPCompat_LfsPlayerPreferences;

internal static partial class ColonyGizmos
{
    private const string LegacyGizmoKind = "gizmos.v1";
    private const string GizmoKindPrefix = "gizmos.v2.";
    private const string EmptyGizmoRecord = "0:";
    private const int MaxStoredPawnBars = 256;

    private static string Exchange(PlayerPreferenceStore store, int colony, string id, int revision, string payload)
    {
        Require(store != null && colony >= 0 && ValidId(id));
        bool write = !string.IsNullOrEmpty(payload);
        Require(!write || id != "index");

        string partition = "colony:" + colony.ToString(CultureInfo.InvariantCulture);
        string result;
        string changedIndex = null;
        bool committedWrite = false;
        lock (store)
        {
            string legacy = store.Read(partition, LegacyGizmoKind);
            var migration = legacy == null ? null : SplitLegacyGizmos(legacy);
            string ReadRecord(string recordId)
            {
                if (migration != null && migration.TryGetValue(recordId, out var migrated))
                    return migrated;
                return store.Read(partition, GizmoKindPrefix + recordId) ?? EmptyGizmoRecord;
            }

            result = ReadRecord(id);
            int current = Revision(result);
            if (write && revision == current)
            {
                var decoded = DecodeBar(payload);
                result = GizmoRecord(checked(current + 1), payload);
                if (id.StartsWith("pawn.", StringComparison.Ordinal))
                {
                    string pawnId = id.Substring("pawn.".Length);
                    string indexRecord = ReadRecord("index");
                    int indexRevision = Revision(indexRecord);
                    var entries = indexRevision == 0
                        ? new SortedDictionary<string, bool>(StringComparer.Ordinal)
                        : DecodeIndex(GizmoPayload(indexRecord));
                    bool exists = entries.TryGetValue(pawnId, out var wasEnabled);
                    Require(exists || entries.Count < MaxStoredPawnBars);
                    if (!exists || wasEnabled != decoded.Enabled)
                    {
                        entries[pawnId] = decoded.Enabled;
                        changedIndex = GizmoRecord(checked(indexRevision + 1), EncodeIndex(entries));
                    }
                }
                committedWrite = true;
            }

            if (migration != null)
                foreach (var record in migration)
                    store.Store(partition, GizmoKindPrefix + record.Key, record.Value);
            if (committedWrite)
            {
                store.Store(partition, GizmoKindPrefix + id, result);
                if (changedIndex != null)
                    store.Store(partition, GizmoKindPrefix + "index", changedIndex);
            }
            if (migration != null)
                store.Remove(partition, LegacyGizmoKind);
        }

        if (committedWrite)
            Publish(colony, id, result);
        if (changedIndex != null)
            Publish(colony, "index", changedIndex);
        return result;
    }

    private static Dictionary<string, string> SplitLegacyGizmos(string record)
    {
        int revision = Revision(record);
        Require(revision > 0);
        var legacy = Decode(GizmoPayload(record));
        var activePawns = new HashSet<string>(legacy.Enabled, StringComparer.Ordinal);
        var migrated = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["default"] = GizmoRecord(revision, EncodeBar(legacy.Single)),
            ["multi"] = GizmoRecord(revision, EncodeBar(legacy.Multi)),
        };
        var entries = new SortedDictionary<string, bool>(StringComparer.Ordinal);
        foreach (var pawn in legacy.Pawns)
        {
            string id = "pawn." + pawn.Key;
            Require(ValidId(id));
            bool isEnabled = activePawns.Contains(pawn.Key);
            entries.Add(pawn.Key, isEnabled);
            migrated.Add(id, GizmoRecord(revision, EncodeBar(pawn.Value, isEnabled)));
        }
        migrated.Add("index", GizmoRecord(revision, EncodeIndex(entries)));
        return migrated;
    }

    private static string GizmoRecord(int revision, string payload)
    {
        return revision.ToString(CultureInfo.InvariantCulture) + ":" + payload;
    }

    private static string GizmoPayload(string record) => record.Substring(record.IndexOf(':') + 1);
}
