using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;

namespace Aetherion.CaravanPlanning;

// CT 0.64 records game calls from a modded click. Each recorded call can
// snapshot the whole watched state. Use its own thread-local lookup scope
// only around a stack comparison or an automatic change to a draft row.
internal static class LocalLookups
{
    private static AccessTools.FieldRef<int> depth, gui;
    private static AccessTools.FieldRef<bool> click;
    private static Func<bool> recording;

    internal static void Install(Harmony h)
    {
        var calls = AccessTools.TypeByName("ColonyTogether.GenericGameCalls");
        if (calls == null || calls.Module.ModuleVersionId != TradeRoom.VerifiedModule) return;

        AccessTools.FieldRef<T> Bind<T>(string name)
        {
            var field = AccessTools.DeclaredField(calls, name);
            if (field == null || !field.IsStatic || field.FieldType != typeof(T) ||
                !field.IsDefined(typeof(ThreadStaticAttribute), false)) throw new MissingFieldException(name);
            return AccessTools.StaticFieldRefAccess<T>(field);
        }

        depth = Bind<int>("OwnLookups");
        gui = Bind<int>("InGui");
        click = Bind<bool>("ClickPass");
        var gate = AccessTools.PropertyGetter(calls, "Recording").CreateDelegate<Func<bool>>();
        foreach (var name in new[] { "AddToTransferables", "SelectApproximateBestTravelSupplies",
            "AddFoodItem", "AddOneIfMassAllows" })
            h.Patch(AccessTools.DeclaredMethod(typeof(Dialog_FormCaravan), name),
                transpiler: new HarmonyMethod(typeof(LocalLookups), nameof(AutomaticCalls)));
        recording = gate;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly bool entered;
        internal Scope(bool enter)
        {
            entered = enter;
            if (enter)
            {
                depth()++;
                Opening.NoteLookup();
            }
        }

        public void Dispose()
        {
            if (entered) depth()--;
        }
    }

    internal static Scope Enter() =>
        new(recording != null && gui() > 0 && click() && depth() == 0 && recording());

    // Keep AdjustTo/By themselves intact. Direct player edits and DragSelect,
    // cargo, ownership checks and the Send action never enter these wrappers.
    private static void SetAmount(Transferable row, int amount)
    {
        using var scope = row?.GetType() == typeof(TransferableOneWay) ? Enter() : default;
        row.AdjustTo(amount);
    }

    private static void AddAmount(Transferable row, int amount)
    {
        using var scope = row?.GetType() == typeof(TransferableOneWay) ? Enter() : default;
        row.AdjustBy(amount);
    }

    private static IEnumerable<CodeInstruction> AutomaticCalls(IEnumerable<CodeInstruction> instructions,
        MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        bool add = __originalMethod.Name == "AddOneIfMassAllows";
        var method = AccessTools.DeclaredMethod(typeof(Transferable), add ? nameof(Transferable.AdjustBy) : nameof(Transferable.AdjustTo));
        var sites = code.Where(i => i.Calls(method)).ToList();
        if (sites.Count != (__originalMethod.Name == "SelectApproximateBestTravelSupplies" ? 4 : 1))
            throw new InvalidOperationException("Unexpected automatic adjustment sites in " + __originalMethod.Name);
        var wrapper = AccessTools.DeclaredMethod(typeof(LocalLookups), add ? nameof(AddAmount) : nameof(SetAmount));
        foreach (var site in sites)
        {
            site.opcode = OpCodes.Call;
            site.operand = wrapper;
        }
        return code;
    }
}
