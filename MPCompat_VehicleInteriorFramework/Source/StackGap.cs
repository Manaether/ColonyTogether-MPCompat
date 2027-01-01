using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

// Optional integration. CT's generic settings capture serializes StorageSettings
// (including Stack gap's ExposeData hook) through the existing TabStore bridge.
internal static class StackGap
{
    private static MethodInfo get, upper, lower, remaining;

    internal static void Install(Harmony h)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "StackGap");
        if (assembly == null) return;
        Type Gap(string type) => assembly.GetType("StorageUpperBound." + type, true);
        var helper = Gap("PatchHelper");
        var data = Gap("StackGapData");
        get = AccessTools.DeclaredMethod(Gap("StorageManager"), "GetOrNull", new[] { typeof(StorageSettings) });
        upper = AccessTools.DeclaredMethod(data, "AffectUp", Type.EmptyTypes);
        lower = AccessTools.DeclaredMethod(data, "AffectDn", Type.EmptyTypes);
        remaining = AccessTools.DeclaredMethod(helper, "RemainingFor", new[] { typeof(SlotGroup), typeof(Thing), data });
        if (get?.ReturnType != data || upper?.ReturnType != typeof(bool) || lower?.ReturnType != typeof(bool) ||
            remaining?.ReturnType != typeof(int)) throw new MissingMemberException("Stack gap storage controls");
        h.Patch(AccessTools.DeclaredMethod(helper, "CascadeEject", new[] { typeof(IStoreSettingsParent), typeof(int) }),
            prefix: new HarmonyMethod(typeof(StackGap), nameof(CanEject)));
    }

    // Changing a limit is an XML edit. A guest UI must never move actual stacks.
    private static bool CanEject() => !Bridge.Active || Bridge.Host;

    // VF inventory transfers bypass ordinary hauling. Leave excess in the
    // vehicle inventory, still counted by Payload and available to unload.
    internal static int Fits(CargoBox box, Thing stack)
    {
        if (get == null) return stack.stackCount;
        var data = get.Invoke(null, new object[] { box.GetStoreSettings() });
        if (data == null || (upper.Invoke(data, null) is false && lower.Invoke(data, null) is false))
            return stack.stackCount;
        var group = box.GetSlotGroup();
        if (group == null) return 0;
        int room = (int)remaining.Invoke(null, new[] { group, stack, data });
        return Math.Clamp(room, 0, stack.stackCount);
    }
}
