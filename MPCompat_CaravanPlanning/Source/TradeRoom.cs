using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace Aetherion.CaravanPlanning;

internal static class TradeRoom
{
    // FindItem is private to CT. Its map-first lookup was checked on this
    // 0.64 build. Other builds keep the stock lookup even if the name matches.
    internal static readonly Guid VerifiedModule = new("756c567e-e714-4b13-820a-276642c1c53f");
    private static readonly ConditionalWeakTable<object, MapIndex> windows = new();
    private static readonly AccessTools.FieldRef<List<Thing>,int> Version =
        AccessTools.FieldRefAccess<List<Thing>,int>("_version");

    [ThreadStatic] private static RefreshScope scope;

    private sealed class MapIndex
    {
        private List<Thing> source;
        private int revision;
        private Dictionary<int, Thing> byId;
        internal Dictionary<int, Thing> Lookup(List<Thing> all)
        {
            int current = Version(all);
            if (!ReferenceEquals(source, all) || revision != current)
            {
                byId = IndexItems(all);
                source = all;
                revision = current;
            }
            return byId;
        }
    }

    private struct RefreshScope(Map map, object window)
    {
        internal readonly Map Map = map;
        internal readonly object Window = window;
        internal Dictionary<int, Thing> Inventory;
    }

    private readonly record struct SavedScope(RefreshScope Previous);

    private static MethodInfo original;
    private static Func<Map, int, Thing> findOriginal;

    internal static void Install(string patchId)
    {
        var window = AccessTools.TypeByName("ColonyTogether.EventRoomTradeWindow");
        if (window == null || window.Module.ModuleVersionId != VerifiedModule)
            return;

        var trade = window.Assembly.GetType("ColonyTogether.MmoTrade");
        var item = window.Assembly.GetType("ColonyTogether.MmoTradeItem");
        if (trade == null || item == null)
            return;

        var offers = typeof(IReadOnlyDictionary<,>).MakeGenericType(typeof(int), item);
        var refresh = AccessTools.DeclaredMethod(window, "Refresh", new[] { typeof(Map), offers });
        original = AccessTools.DeclaredMethod(trade, "FindItem", new[] { typeof(Map), typeof(int) });
        if (refresh == null || original?.ReturnType != typeof(Thing) || !original.IsStatic ||
            Harmony.GetPatchInfo(original)?.Owners.Count > 0)
            return;

        var harmony = new Harmony(patchId);
        try
        {
            findOriginal = original.CreateDelegate<Func<Map, int, Thing>>();
            harmony.Patch(refresh,
                prefix: new HarmonyMethod(typeof(TradeRoom), nameof(BeginRefresh)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(TradeRoom), nameof(EndRefresh)),
                transpiler: new HarmonyMethod(typeof(TradeRoom), nameof(ReplaceFind)));
        }
        catch (Exception ex)
        {
            harmony.Unpatch(refresh, HarmonyPatchType.All, patchId);
            Log.Warning("[Caravan Planning] Event room trade optimization unavailable. " + ex.GetBaseException().Message);
        }
    }

    private static void BeginRefresh(Map __0, object __instance, out SavedScope? __state)
    {
        __state = new SavedScope(scope);
        scope = new RefreshScope(__0, __instance);
    }

    private static void EndRefresh(SavedScope? __state)
    {
        if (__state.HasValue)
            scope = __state.Value.Previous;
    }

    private static IEnumerable<CodeInstruction> ReplaceFind(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var calls = code.Where(instruction => instruction.Calls(original)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("Unexpected event room item lookup.");

        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(TradeRoom), nameof(FindForRefresh));
        return code;
    }

    private static Thing FindForRefresh(Map map, int id)
    {
        if (map == null || scope.Map != map)
            return findOriginal(map, id);

        var index = windows.GetOrCreateValue(scope.Window).Lookup(map.listerThings.AllThings);
        if (index.TryGetValue(id, out var item)) return item;
        // A pawn can change inventory without changing the map's spawned list.
        scope.Inventory ??= IndexItems(
            map.mapPawns.AllPawnsSpawned.Where(pawn => pawn.inventory != null)
                .SelectMany(pawn => pawn.inventory.innerContainer));
        return scope.Inventory.GetValueOrDefault(id);
    }

    private static Dictionary<int, Thing> IndexItems(IEnumerable<Thing> spawned)
    {
        spawned.TryGetNonEnumeratedCount(out int count);
        var items = new Dictionary<int, Thing>(count);
        foreach (var thing in spawned)
            items.TryAdd(thing.thingIDNumber, thing);
        return items;
    }
}
