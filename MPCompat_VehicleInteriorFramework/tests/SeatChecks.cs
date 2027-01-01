using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using Verse;

internal static class SeatChecks
{
    private static Thing seat;
    private static bool Spawned(Thing __instance, ref bool __result)
    {
        if (!ReferenceEquals(__instance, seat)) return true;
        __result = true;
        return false;
    }

    internal static void Run(Harmony sandbox, Action<bool, string> check)
    {
        seat = (Thing)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building"));
        var notify = AccessTools.DeclaredMethod(Bridge.Vif("RVwithPD.RemoteBox.RemoteBox_Building"),
            "Notify_SettingsChanged", Type.EmptyTypes);
        var spawned = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned));
        sandbox.Patch(spawned, prefix: new HarmonyMethod(typeof(SeatChecks), nameof(Spawned)));
        try
        {
            check(seat.Spawned && seat is not IHaulSource, "VIF cab seat is not a haul source");
            notify.Invoke(seat, null);
            check(Harmony.GetPatchInfo(notify)?.Owners.Contains(Startup.Id) == true, "spawned seat accepts CT storage refresh");
            var bookcase = RuntimeHelpers.GetUninitializedObject(typeof(Building_Bookcase));
            check(AccessTools.Method(typeof(Startup), "IsHaulSource").Invoke(null, new[] { bookcase }) is true,
                "seat guard leaves legitimate haul sources enabled");
        }
        finally
        {
            sandbox.Unpatch(spawned, HarmonyPatchType.Prefix, sandbox.Id);
            seat = null;
        }
    }
}
