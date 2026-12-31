using MPCompat_VehicleInteriorFramework;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

internal static class CaravanChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var owner = AccessTools.Method(typeof(CaravanUtility), nameof(CaravanUtility.IsOwner), new[] { typeof(Pawn), typeof(RimWorld.Faction) });
        check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(CaravanBridge), "CanLead")).Any(i => i.Calls(owner)),
            "use CT's caravan ownership check even for an already boarded driver");
        check(new CaravanBridge.Bindings().Start.DeclaringType?.FullName ==
            "VehicleInteriorFramework.LordJob_PrepareInteriorCaravan", "bind installed host packing and ownership methods");
        check(CaravanBridge.ValidRows(new[] { 1, 1, 12, 4, 2, 29, 30 }), "accept bounded caravan rows");
        check(!CaravanBridge.ValidRows(new[] { 1, 1, 12, 4, 2, 29, 12 }), "reject duplicate things across rows");
        check(!CaravanBridge.ValidRows(new[] { 1, 1, 12, 4, 2, 29 }), "reject incomplete caravan rows");
        check(!CaravanBridge.ValidRows(new[] { 0, 1, 12 }), "reject zero requested amount");
        check(!CaravanBridge.ValidRows(new[] { 1, 1, -12 }), "reject invalid thing identities");
        check(!CaravanBridge.ValidRows(new[] { 1, int.MaxValue, 12 }), "reject oversized rows before arithmetic");
        check(!CaravanBridge.ValidRows(Array.Empty<int>()), "reject empty manifest");
        check(CaravanBridge.ValidSeats(new[] { 21, 12, 0, 22, 12, 0 }), "allow two pawn assignments to same role");
        check(!CaravanBridge.ValidSeats(new[] { 21, 12, 0, 21, 12, 1 }), "reject multiple role assignments for the same pawn");
        check(!CaravanBridge.ValidSeats(new[] { 21, 12 }), "reject incomplete seat assignment");
        check(!CaravanBridge.ValidSeats(new[] { 21, 12, -1 }), "reject invalid seat index");
    }
}
