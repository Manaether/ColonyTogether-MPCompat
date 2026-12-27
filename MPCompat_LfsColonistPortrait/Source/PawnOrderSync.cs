using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    internal static class PawnOrderSync
    {
        private const int MaxBatchPawns = 256;
        private const int MaxPayloadLength = 4096;

        private static string setDisplayOrdersActionId;
        private static FieldInfo clusterPawnsField;
        private static PropertyInfo clusterFoldedProp;
        private static FieldInfo barLayoutTuckedField;

        internal static void Install(Harmony harmony)
        {
            if (!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)))
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] ControlRefusal unavailable; pawn order relay was not installed.");
                return;
            }

            Type barDrawerType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.BarDrawer");
            Type clusterType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.Cluster");
            Type barLayoutType = AccessTools.TypeByName("UIRethemed.ColonistPortrait.BarLayout");

            MethodInfo reorderMethod = barDrawerType != null && clusterType != null
                ? AccessTools.Method(barDrawerType, "Reorder", new[] { clusterType, typeof(int), typeof(int) })
                : null;
            MethodInfo placeMethod = barDrawerType != null
                ? AccessTools.Method(barDrawerType, "Place", new[] { typeof(Pawn), typeof(int) })
                : null;

            clusterPawnsField = clusterType != null ? AccessTools.Field(clusterType, "pawns") : null;
            clusterFoldedProp = clusterType != null ? AccessTools.Property(clusterType, "Folded") : null;
            barLayoutTuckedField = barLayoutType != null ? AccessTools.Field(barLayoutType, "Tucked") : null;

            if (reorderMethod == null || placeMethod == null || clusterPawnsField == null || clusterFoldedProp == null)
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] Expected BarDrawer/Cluster members missing; pawn order relay was not installed.");
                return;
            }

            setDisplayOrdersActionId = Multiplayer.RegisterAction(
                typeof(PawnOrderSync),
                nameof(SetPawnDisplayOrdersAction),
                version: 2,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(setDisplayOrdersActionId))
            {
                Log.Error("[MPCompat_LfsColonistPortrait] Failed to register SetPawnDisplayOrdersAction.");
                return;
            }

            harmony.Patch(reorderMethod, prefix: new HarmonyMethod(typeof(PawnOrderSync), nameof(BarDrawer_Reorder_Prefix)));
            harmony.Patch(placeMethod, prefix: new HarmonyMethod(typeof(PawnOrderSync), nameof(BarDrawer_Place_Prefix)));
        }

        private static bool BarDrawer_Reorder_Prefix(object cluster, int from, int to)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;

            if (cluster == null)
                return false;

            bool folded = clusterFoldedProp.GetValue(cluster, null) is bool b && b;
            var pawns = clusterPawnsField.GetValue(cluster) as List<Pawn>;
            if (folded || pawns == null || from < 0 || from >= pawns.Count)
                return false;

            Pawn moving = pawns[from];
            Pawn target = (to >= 0 && to < pawns.Count) ? pawns[to] : null;
            if (moving?.playerSettings == null)
                return false;

            int num;
            if (target != null)
            {
                if (target.playerSettings == null)
                    return false;
                num = target.playerSettings.displayOrder;
            }
            else
            {
                Pawn last = pawns[pawns.Count - 1];
                if (last?.playerSettings == null)
                    return false;
                num = last.playerSettings.displayOrder + 1;
            }

            var seen = new HashSet<Pawn>();
            var planned = new Dictionary<Pawn, int>();

            ColonistBar bar = Find.ColonistBar;
            if (bar?.Entries != null)
            {
                foreach (ColonistBar.Entry entry in bar.Entries)
                {
                    Pawn pawn = entry.pawn;
                    if (pawn?.playerSettings == null || !seen.Add(pawn))
                        continue;

                    int cur = pawn.playerSettings.displayOrder;
                    int next;
                    if (cur == num)
                    {
                        next = (target != null && pawns.Contains(pawn)) ? cur + 1 : cur;
                    }
                    else if (cur > num)
                    {
                        next = cur + 1;
                    }
                    else
                    {
                        next = cur - 1;
                    }

                    planned[pawn] = next;
                }
            }

            planned[moving] = num;
            RequestDisplayOrderUpdate(planned);
            return false;
        }

        private static bool BarDrawer_Place_Prefix(Pawn pawn, int order)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;

            if (pawn?.playerSettings == null)
                return false;

            var seen = new HashSet<Pawn> { pawn };
            var planned = new Dictionary<Pawn, int>();

            ColonistBar bar = Find.ColonistBar;
            if (bar?.Entries != null)
            {
                foreach (ColonistBar.Entry entry in bar.Entries)
                {
                    ConsiderBump(entry.pawn, order, seen, planned);
                }
            }

            if (barLayoutTuckedField?.GetValue(null) is List<Pawn> tucked)
            {
                foreach (Pawn item in tucked)
                {
                    ConsiderBump(item, order, seen, planned);
                }
            }

            planned[pawn] = order;
            RequestDisplayOrderUpdate(planned);
            return false;
        }

        private static void ConsiderBump(Pawn other, int order, HashSet<Pawn> seen, Dictionary<Pawn, int> planned)
        {
            if (other?.playerSettings != null && seen.Add(other) && other.playerSettings.displayOrder >= order)
            {
                planned[other] = other.playerSettings.displayOrder + 1;
            }
        }

        private static void RequestDisplayOrderUpdate(Dictionary<Pawn, int> planned)
        {
            if (string.IsNullOrEmpty(setDisplayOrdersActionId) || planned.Count == 0)
                return;

            int localSlot = Multiplayer.LocalPlayer;
            var confirmedBatch = new List<KeyValuePair<Pawn, int>>();
            var tokens = new List<string>();

            foreach (KeyValuePair<Pawn, int> kv in planned)
            {
                Pawn pawn = kv.Key;
                int newOrder = kv.Value;

                if (pawn == null || pawn.Discarded || pawn.playerSettings == null)
                    continue;

                if (newOrder == pawn.playerSettings.displayOrder)
                    continue;

                if (!Multiplayer.CanControl(localSlot, pawn))
                    continue;

                confirmedBatch.Add(kv);
                tokens.Add(
                    pawn.thingIDNumber.ToString(CultureInfo.InvariantCulture)
                    + ":"
                    + newOrder.ToString(CultureInfo.InvariantCulture));

                if (confirmedBatch.Count > MaxBatchPawns)
                {
                    Log.Warning("[MPCompat_LfsColonistPortrait] Too many pawns to reorder in a single request.");
                    return;
                }
            }

            if (confirmedBatch.Count == 0)
                return;

            string payload = string.Join(",", tokens);
            if (payload.Length > MaxPayloadLength)
            {
                Log.Warning("[MPCompat_LfsColonistPortrait] Pawn order update payload exceeded maximum length and was skipped.");
                return;
            }

            Game sentGame = Current.Game;
            Multiplayer.RequestAction(
                setDisplayOrdersActionId,
                2,
                new object[] { payload },
                (status, result, reason) =>
                {
                    if (status == ActionStatus.Completed && result is string appliedIds)
                    {
                        if (!ReferenceEquals(Current.Game, sentGame) || Current.ProgramState != ProgramState.Playing)
                            return;

                        var applied = new HashSet<string>(appliedIds.Split(','), StringComparer.Ordinal);
                        foreach (KeyValuePair<Pawn, int> kv in confirmedBatch)
                        {
                            if (kv.Key != null && !kv.Key.Discarded && kv.Key.playerSettings != null
                                && applied.Contains(kv.Key.thingIDNumber.ToString(CultureInfo.InvariantCulture)))
                            {
                                kv.Key.playerSettings.displayOrder = kv.Value;
                            }
                        }

                        Find.ColonistBar?.MarkColonistsDirty();
                        MainTabWindowUtility.NotifyAllPawnTables_PawnsChanged();
                    }
                    else if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        Log.Warning("[MPCompat_LfsColonistPortrait] Pawn order action refused: " + (reason ?? "no reason"));
                    }
                });
        }

        private static string SetPawnDisplayOrdersAction(string updatesCsv)
        {
            int playerSlot = Multiplayer.CurrentPlayer;
            MpPlayer caller = Multiplayer.Players.FirstOrDefault(p => p.Slot == playerSlot);
            if (caller != null && caller.IsSpectator)
                throw new InvalidOperationException("Spectators cannot reorder colonists.");

            if (string.IsNullOrWhiteSpace(updatesCsv) || updatesCsv.Length > MaxPayloadLength)
                throw new InvalidOperationException("Invalid pawn order payload.");

            string[] parts = updatesCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Length > MaxBatchPawns)
                throw new InvalidOperationException("Invalid pawn order batch size.");

            var desired = new Dictionary<int, int>();
            foreach (string rawPart in parts)
            {
                string part = rawPart.Trim();
                int sep = part.IndexOf(':');
                if (sep <= 0 || sep == part.Length - 1 || part.IndexOf(':', sep + 1) >= 0)
                    throw new InvalidOperationException("Malformed pawn order entry.");

                string idStr = part.Substring(0, sep);
                string orderStr = part.Substring(sep + 1);
                if (!int.TryParse(idStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    || !int.TryParse(orderStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int order))
                {
                    throw new InvalidOperationException("Invalid pawn order integer value.");
                }

                desired[id] = order;
            }

            if (desired.Count == 0)
                throw new InvalidOperationException("No valid pawn order updates provided.");

            var visited = new HashSet<int>();
            var applied = new List<string>();
            int refused = 0;
            string lastRefusal = null;

            void ProcessPawn(Pawn pawn)
            {
                if (pawn == null)
                    return;

                int id = pawn.thingIDNumber;
                if (!desired.TryGetValue(id, out int targetOrder) || !visited.Add(id))
                    return;

                string refusal = Multiplayer.ControlRefusal(playerSlot, pawn);
                if (refusal.Length != 0)
                {
                    refused++;
                    lastRefusal = refusal;
                    return;
                }

                if (pawn.Discarded || pawn.playerSettings == null)
                    return;

                using (Multiplayer.ColonyScope(pawn.Faction))
                {
                    pawn.playerSettings.displayOrder = targetOrder;
                }
                applied.Add(id.ToString(CultureInfo.InvariantCulture));
            }

            if (Find.Maps != null)
            {
                foreach (Map map in Find.Maps)
                {
                    if (visited.Count >= desired.Count)
                        break;

                    if (map?.mapPawns?.AllPawns == null)
                        continue;

                    foreach (Pawn pawn in map.mapPawns.AllPawns)
                    {
                        ProcessPawn(pawn);
                        if (visited.Count >= desired.Count)
                            break;
                    }
                }
            }

            if (visited.Count < desired.Count && Find.WorldObjects?.Caravans != null)
            {
                foreach (Caravan caravan in Find.WorldObjects.Caravans)
                {
                    if (visited.Count >= desired.Count)
                        break;

                    if (caravan?.PawnsListForReading == null)
                        continue;

                    foreach (Pawn pawn in caravan.PawnsListForReading)
                    {
                        ProcessPawn(pawn);
                        if (visited.Count >= desired.Count)
                            break;
                    }
                }
            }

            if (visited.Count < desired.Count && Find.WorldPawns?.AllPawnsAliveOrDead != null)
            {
                foreach (Pawn pawn in Find.WorldPawns.AllPawnsAliveOrDead)
                {
                    ProcessPawn(pawn);
                    if (visited.Count >= desired.Count)
                        break;
                }
            }

            if (applied.Count == 0 && refused > 0)
                throw new InvalidOperationException(lastRefusal ?? "You cannot reorder those colonists.");

            if (applied.Count > 0)
            {
                Find.ColonistBar?.MarkColonistsDirty();
                MainTabWindowUtility.NotifyAllPawnTables_PawnsChanged();
            }
            return string.Join(",", applied);
        }
    }
}
