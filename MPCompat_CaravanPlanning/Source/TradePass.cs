using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Aetherion.CaravanPlanning;

internal static class TradePass
{
    // Walking a short list costs less than entering the cache.
    private const int MinimumStacks = 16;

    [ThreadStatic] private static Counts row;

    private struct Counts
    {
        internal Tradeable Tradeable;
        internal int? Colony;
        internal int? Trader;
    }

    private readonly record struct RowScope(Counts Previous);

    private static void BeginRow(Tradeable __1, out RowScope? __state)
    {
        __state = new RowScope(row);
        row = default;
        if (__1?.GetType() == typeof(Tradeable) &&
            (__1.thingsColony.Count >= MinimumStacks || __1.thingsTrader.Count >= MinimumStacks))
            row.Tradeable = __1;
    }

    private static void EndRow(RowScope? __state)
    {
        if (__state.HasValue)
            row = __state.Value.Previous;
    }

    // This scope covers only a single rendered row. The optimizer never holds
    // stock between GUI calls or enters deal execution or host validation.
    private static bool ReuseCount(Tradeable __instance, Transactor __0, ref int __result)
    {
        if (row.Tradeable != __instance)
            return true;

        var saved = __0 == Transactor.Colony ? row.Colony : row.Trader;
        if (!saved.HasValue)
            return true;

        __result = saved.Value;
        return false;
    }

    private static void RememberCount(Tradeable __instance, Transactor __0, int __result)
    {
        if (row.Tradeable != __instance)
            return;

        if (__0 == Transactor.Colony)
            row.Colony = __result;
        else
            row.Trader = __result;
    }

    internal static void Install(Harmony harmony)
    {
        InstallRows(harmony);
        TradeRoom.Install(harmony.Id + ".ct");
    }

    private static void InstallRows(Harmony harmony)
    {
        var count = AccessTools.DeclaredMethod(typeof(Tradeable), nameof(Tradeable.CountHeldBy),
            new[] { typeof(Transactor) });
        var draw = AccessTools.DeclaredMethod(typeof(TradeUI), nameof(TradeUI.DrawTradeableRow),
            new[] { typeof(Rect), typeof(Tradeable), typeof(int) });
        if (count == null || draw == null || Harmony.GetPatchInfo(count)?.Owners.Count > 0)
            return;

        try
        {
            harmony.Patch(count, prefix: Hook(nameof(ReuseCount)), postfix: Hook(nameof(RememberCount)));
            PatchDraw(harmony, draw);
        }
        catch
        {
            harmony.Unpatch(count, HarmonyPatchType.All, harmony.Id);
            harmony.Unpatch(draw, HarmonyPatchType.All, harmony.Id);
            throw;
        }

        InstallRevisedRows(harmony);
    }

    private static void InstallRevisedRows(Harmony harmony)
    {
        var patched = new MethodInfo[2];
        try
        {
            var revised = AccessTools.TypeByName("TradeUI.TradeUIRework");
            if (revised == null)
                return;

            var revisedRows = AccessTools.Inner(revised, "Harmony_DialogTrade_FillMainRect");
            if (revisedRows == null)
                return;

            var goods = AccessTools.DeclaredMethod(revisedRows, "MyDrawTradableRow",
                new[] { typeof(Rect), typeof(Tradeable), typeof(int), typeof(bool) });
            var currency = AccessTools.DeclaredMethod(revised, "DrawCurrencyTradableRow",
                new[] { typeof(Rect), typeof(Tradeable), typeof(bool) });
            if (goods == null || currency == null)
                return;

            patched[0] = goods;
            PatchDraw(harmony, goods);
            patched[1] = currency;
            PatchDraw(harmony, currency);
        }
        catch (Exception ex)
        {
            foreach (var target in patched)
                if (target != null)
                    harmony.Unpatch(target, HarmonyPatchType.All, harmony.Id);
            Log.Warning("[Caravan Planning] Trade UI Revised row optimization unavailable. " + ex.GetBaseException().Message);
        }
    }

    private static HarmonyMethod Hook(string name) => new(typeof(TradePass), name);

    private static void PatchDraw(Harmony harmony, MethodInfo target) =>
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(TradePass), nameof(BeginRow)) { priority = Priority.First },
            finalizer: Hook(nameof(EndRow)));
}
