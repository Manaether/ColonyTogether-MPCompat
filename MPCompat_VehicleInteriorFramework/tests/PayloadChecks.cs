using MPCompat_VehicleInteriorFramework;
using Verse;
using System.Runtime.CompilerServices;

internal static class PayloadChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(Payload.Allow(100, 84, 0, 4, 5) == 4, "partial haul at the exact weight boundary");
        check(Payload.Allow(100, 84, 8, 4, 5) == 2, "reserve mass for concurrent floor deliveries");
        check(Payload.Allow(104, 84, 0, 4, 5) == 5, "increased capacity admits another unit");
        check(Payload.Allow(100, 101, 0, 0, 5) == 0, "overloaded interior refuses even massless cargo");
        check(Payload.Allow(100, 100, 0, 0, 5) == 5, "massless cargo allowed at capacity");
        check(Payload.Allow(1, 0, 0, 0.1f, 11) == 10, "fractional stack mass at capacity");
        check(Payload.Allow(float.PositiveInfinity, 0, 0, 1, 5) == 0 &&
            Payload.Allow(10, float.NaN, 0, 1, 5) == 0, "reject invalid mass inputs");
        check(!Payload.SelectionFits(new[] { 70f, 30f }, new[] { (45f, 2) }),
            "reject indivisible pieces that cannot share the larger vehicle");
        check(!Payload.SelectionFits(new[] { 70f, 30f }, new[] { (25f, 4) }),
            "a row cannot split its last unit across vehicles");
        check(Payload.SelectionFits(new[] { 70f, 30f }, new[] { (10f, 10) }),
            "a stack may span the full mixed fleet");
        check(!Payload.SelectionFits(new[] { 100f }, new[] { (20f, 3), (15f, 3) }),
            "combine the selected rows before allowing departure");
        var stack = (Thing)RuntimeHelpers.GetUninitializedObject(typeof(Thing));
        stack.def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        stack.thingIDNumber = 42;
        stack.stackCount = 3;
        check(Payload.Sum(new[] { stack, stack }, t => 2f) == 6, "duplicate inventory references counted once");
    }
}
