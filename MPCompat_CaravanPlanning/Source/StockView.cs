using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Aetherion.CaravanPlanning;

// Only the two drawing sites in CT 0.64. No host command, deal or quote uses
// this index. Eligibility still runs on every pass for the acting faction.
internal sealed class StockView
{
    private static readonly ConditionalWeakTable<object,StockView> windows = new();
    private static readonly AccessTools.FieldRef<List<Thing>,int> Version =
        AccessTools.FieldRefAccess<List<Thing>,int>("_version");
    private static MethodInfo offerable;
    private static Func<Thing,Faction,Map,bool> canOffer;
    private List<Thing> source;
    private int revision;
    private readonly List<Thing> candidates = new();
    private readonly List<Thing> previous = new();
    private readonly List<string> labels = new();
    private CultureInfo culture;
    private List<Thing> sorted;

    private static List<Thing> Candidates(List<Thing> all, object window)
    {
        var view = windows.GetOrCreateValue(window);
        int revision = Version(all);
        if (!ReferenceEquals(view.source, all) || view.revision != revision)
        {
            view.candidates.Clear();
            foreach (var t in all)
                if (t.def.category == ThingCategory.Item) view.candidates.Add(t);
            view.source = all;
            view.revision = revision;
        }
        return view.candidates;
    }

    private static IEnumerable<Thing> Eligible(Map map, Faction side, object window)
    {
        if (map.ParentFaction == side)
            foreach (var t in Candidates(map.listerThings.AllThings, window))
                if (t.Spawned && canOffer(t, side, map)) yield return t;

        foreach (var pawn in map.mapPawns.SpawnedPawnsInFaction(side))
            if (pawn.inventory != null)
                foreach (var t in pawn.inventory.innerContainer)
                    if (canOffer(t, side, map)) yield return t;
    }

    // MmoTradeWindow reads the ordered list without mutating it. Compare each
    // live result by identity, order and label, preserving stable ties.
    private static List<Thing> Sorted(IEnumerable<Thing> eligible, Func<Thing,string> label, object window)
    {
        var view = windows.GetOrCreateValue(window);
        int i = 0;
        var old = view.sorted;
        // If a third-party eligibility check throws midway, force a fresh sort on recovery.
        view.sorted = null;
        bool dirty = old == null || !ReferenceEquals(view.culture, CultureInfo.CurrentCulture);
        foreach (var t in eligible)
        {
            string key = label(t);
            if (i == view.previous.Count)
            {
                view.previous.Add(t);
                view.labels.Add(key);
                dirty = true;
            }
            else if (!ReferenceEquals(t, view.previous[i]) || key != view.labels[i])
            {
                view.previous[i] = t;
                view.labels[i] = key;
                dirty = true;
            }
            i++;
        }
        if (i < view.previous.Count)
        {
            view.previous.RemoveRange(i, view.previous.Count - i);
            view.labels.RemoveRange(i, view.labels.Count - i);
            dirty = true;
        }
        if (dirty)
        {
            view.culture = CultureInfo.CurrentCulture;
            view.sorted = view.previous.OrderBy(label).ToList();
        }
        return view.sorted ??= old;
    }

    private static IEnumerable<CodeInstruction> Stock(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        int call = code.FindIndex(i => i.Calls(offerable));
        if (call < 0 || code.Count(i => i.Calls(offerable)) != 1)
            throw new InvalidOperationException("Unexpected trade stock query");
        code[call].opcode = OpCodes.Ldarg_0;
        code[call].operand = null;
        code.Insert(call + 1, CodeInstruction.Call(typeof(StockView), nameof(Eligible)));
        if (__originalMethod.Name == "DoWindowContents")
        {
            int order = code.FindIndex(call + 2, i => i.operand is MethodInfo m &&
                m.DeclaringType == typeof(Enumerable) && m.Name == "OrderBy" &&
                m.GetGenericArguments().SequenceEqual(new[] {typeof(Thing),typeof(string)}));
            if (order < 0 || code[order+1].operand is not MethodInfo list ||
                list.DeclaringType != typeof(Enumerable) || list.Name != "ToList" || list.ReturnType != typeof(List<Thing>))
                throw new InvalidOperationException("Unexpected trade sort");
            code[order].opcode = OpCodes.Ldarg_0;
            code[order].operand = null;
            code[order+1].operand = AccessTools.DeclaredMethod(typeof(StockView), nameof(Sorted));
        }
        return code;
    }

    internal static void Install(Harmony h)
    {
        var trade = AccessTools.TypeByName("ColonyTogether.MmoTrade");
        if (trade == null || trade.Module.ModuleVersionId != TradeRoom.VerifiedModule) return;
        offerable = AccessTools.DeclaredMethod(trade, "Offerable");
        if (Harmony.GetPatchInfo(offerable)?.Owners.Count > 0) return;
        canOffer = AccessTools.DeclaredMethod(trade, "CanOffer").CreateDelegate<Func<Thing,Faction,Map,bool>>();
        foreach (var (name, method) in new[] {("EventRoomTradeWindow","Refresh"), ("MmoTradeWindow","DoWindowContents")})
            h.Patch(AccessTools.DeclaredMethod(trade.Assembly.GetType("ColonyTogether." + name), method),
                transpiler: new HarmonyMethod(typeof(StockView), nameof(Stock)));
    }
}
