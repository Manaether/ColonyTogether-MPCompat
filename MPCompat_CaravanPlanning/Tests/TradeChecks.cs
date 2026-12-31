using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

internal static class TradeChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var type = Assembly.Load("Aetherion.CaravanPlanning").GetType("Aetherion.CaravanPlanning.TradePass");
        check(type != null, "trade optimization available");
        var h = new Harmony("probe.caravan.trade");
        var ctH = new Harmony(h.Id + ".ct");
        var drawH = new Harmony(h.Id + ".draw");
        try
        {
            object Call(string method, params object[] args) =>
                AccessTools.DeclaredMethod(type, method).Invoke(null, args);

            string workshop = Environment.GetEnvironmentVariable("RW_WS");
            string revisedPath = string.IsNullOrEmpty(workshop) ? null :
                Path.Combine(workshop, "2683622537", "v1.7", "Assemblies", "TradeUI.dll");
            MethodInfo revisedGoods = null, revisedCurrency = null;
            if (File.Exists(revisedPath))
            {
                try
                {
                    Assembly.Load("UnityEngine.CoreModule");
                    var revised = Assembly.LoadFrom(revisedPath).GetType("TradeUI.TradeUIRework");
                    revisedGoods = AccessTools.DeclaredMethod(AccessTools.Inner(revised, "Harmony_DialogTrade_FillMainRect"),
                        "MyDrawTradableRow");
                    revisedCurrency = AccessTools.DeclaredMethod(revised, "DrawCurrencyTradableRow");
                }
                catch (FileNotFoundException ex) when (ex.FileName?.StartsWith("UnityEngine.") == true)
                {
                    revisedGoods = revisedCurrency = null;
                    Console.WriteLine("SKIP Trade UI Revised runtime binding requires the game's Unity compatibility loader.");
                }
            }
            Call("Install", h);
            var draw = AccessTools.DeclaredMethod(typeof(TradeUI), nameof(TradeUI.DrawTradeableRow));
            check(Harmony.GetPatchInfo(draw)?.Owners.Contains(h.Id) == true, "trade scope is installed on the actual vanilla row renderer");
            if (revisedGoods != null && revisedCurrency != null)
                check(Harmony.GetPatchInfo(revisedGoods)?.Owners.Contains(h.Id) == true &&
                      Harmony.GetPatchInfo(revisedCurrency)?.Owners.Contains(h.Id) == true,
                    "Trade UI Revised goods and currency renderers use the same scoped cache");

            var first = new Tradeable();
            var second = new Tradeable();
            for (int i = 0; i < 32; i++)
            {
                first.thingsColony.Add(Item(i, 2));
                first.thingsTrader.Add(Item(i + 100, 4));
                second.thingsColony.Add(Item(i + 200, 1));
            }

            object[] firstScope = { first, null };
            Call("BeginRow", firstScope);
            check(first.CountHeldBy(Transactor.Colony) == 64 &&
                first.CountHeldBy(Transactor.Trader) == 128, "trade scope keeps separate exact side counts");
            first.thingsColony[0].stackCount = 3;
            check(first.CountHeldBy(Transactor.Colony) == 64 &&
                second.CountHeldBy(Transactor.Colony) == 32, "repeated row lookups reuse the count for the selected row only");

            object[] nestedScope = { second, null };
            Call("BeginRow", nestedScope);
            check(first.CountHeldBy(Transactor.Colony) == 65, "a nested renderer only reuses its own row");
            Call("EndRow", nestedScope[1]);
            check(first.CountHeldBy(Transactor.Colony) == 64, "leaving a nested renderer restores the parent scope");
            Call("EndRow", firstScope[1]);
            check(first.CountHeldBy(Transactor.Colony) == 65, "outside rendering stock is live");

            Call("BeginRow", firstScope);
            check(first.CountHeldBy(Transactor.Colony) == 65, "the next renderer observes changed stacks");
            first.AdjustTo(-2);
            first.AdjustTo(-3);
            check(first.CountToTransfer == -3 && first.CountHeldBy(Transactor.Colony) == 65,
                "adjusting the amount still uses the normal transfer bounds and updates the selection");
            Call("EndRow", firstScope[1]);

            drawH.Patch(draw, prefix: new HarmonyMethod(typeof(TradeChecks), nameof(ThrowingDraw)));
            try
            {
                TradeUI.DrawTradeableRow(default, first, 0);
                check(false, "draw test exception propagated");
            }
            catch (InvalidOperationException ex) when (ex.Message == "probe trade draw")
            {
                check(first.CountHeldBy(Transactor.Colony) == 66, "a renderer exception discards cached stock");
            }

            var special = new CustomTradeable();
            special.thingsColony.AddRange(first.thingsColony);
            object[] specialScope = { special, null };
            Call("BeginRow", specialScope);
            check(special.CountHeldBy(Transactor.Colony) == 67 &&
                special.CountHeldBy(Transactor.Colony) == 68, "a modded count override remains live");
            Call("EndRow", specialScope[1]);

            var index = type.Assembly.GetType("Aetherion.CaravanPlanning.TradeRoom");
            Thing onMap = Item(17, 1), sameId = Item(17, 2), inventoryOnly = Item(18, 3);
            var lookups = (Dictionary<int, Thing>)AccessTools.DeclaredMethod(index, "IndexItems")
                .Invoke(null, new object[] { new[] { onMap, sameId, inventoryOnly } });
            check(lookups.Count == 2 && ReferenceEquals(lookups[17], onMap) &&
                ReferenceEquals(lookups[18], inventoryOnly), "event room lookup matches map-first and inventory fallback order");

            var ct = AccessTools.TypeByName("ColonyTogether.EventRoomTradeWindow");
            if (ct != null)
            {
                var refresh = AccessTools.DeclaredMethod(ct, "Refresh");
                var find = AccessTools.DeclaredMethod(AccessTools.TypeByName("ColonyTogether.MmoTrade"), "FindItem");
                check(Harmony.GetPatchInfo(refresh)?.Owners.Contains(ctH.Id) == true &&
                      Harmony.GetPatchInfo(find)?.Owners.Contains(ctH.Id) != true,
                    "event room acceleration patches the client refresh call site only");

                var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
                map.listerThings = new ListerThings(ListerThingsUse.Global);
                map.mapPawns = new MapPawns(map);
                map.listerThings.AllThings.Add(onMap);
                object FindForRefresh() => AccessTools.DeclaredMethod(index, "FindForRefresh")
                    .Invoke(null, new object[] { map, 17 });
                object[] roomScope = { map, new object(), null };
                AccessTools.DeclaredMethod(index, "BeginRefresh").Invoke(null, roomScope);
                for (int i = 0; i < 4; i++)
                    check(ReferenceEquals(FindForRefresh(), onMap), "event room finds the same item on query " + (i + 1));
                map.listerThings.AllThings[0] = sameId;
                check(ReferenceEquals(FindForRefresh(), sameId), "same-size map change updates event room ID index");
                AccessTools.DeclaredMethod(index, "EndRefresh").Invoke(null, new[] { roomScope[2] });
                map.listerThings.AllThings[0] = onMap;
                check(ReferenceEquals(FindForRefresh(), onMap), "outside refresh the original stock lookup stays live");
            }
        }
        finally
        {
            drawH.UnpatchAll(drawH.Id);
            ctH.UnpatchAll(ctH.Id);
            h.UnpatchAll(h.Id);
        }
    }

    private static void ThrowingDraw(Tradeable __1)
    {
        __1.CountHeldBy(Transactor.Colony);
        __1.thingsColony[0].stackCount++;
        throw new InvalidOperationException("probe trade draw");
    }

    private static Thing Item(int id, int count)
    {
        var thing = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
        thing.thingIDNumber = id;
        thing.stackCount = count;
        return thing;
    }

    private sealed class CustomTradeable : Tradeable
    {
        private int extra;

        public override int CountHeldBy(Transactor trans) => base.CountHeldBy(trans) + ++extra;
    }
}
