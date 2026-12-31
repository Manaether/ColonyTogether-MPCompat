using System;
using System.Collections.Generic;
using MPCompat_VehicleInteriorFramework;

internal static class OwnershipChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var owners = new Dictionary<int, int>();
        check(Ownership.TryClaim(owners, 42, 4) && owners[42] == 4, "new VIF interior inherits its vehicle colony");
        check(Ownership.TryClaim(owners, 42, 4) && owners.Count == 1, "interior claim is idempotent");
        check(!Ownership.TryClaim(owners, 42, 9) && owners[42] == 4, "interior binding cannot replace another colony claim");
        check(!Ownership.TryClaim(owners, 43, 0) && !owners.ContainsKey(43), "unknown vehicles cannot claim interiors");
        check(Ownership.CanEvacuate(4, 9, 4), "guest evacuates to their own colony");
        check(!Ownership.CanEvacuate(4, 9, 9), "guest cannot evacuate to the vehicle owner's colony");
        check(Ownership.CanEvacuate(0, 9, 9), "unassigned occupants follow their vehicle colony");
        check(!Ownership.CanEvacuate(0, 0, 9), "unowned interiors never choose an arbitrary home");
    }
}
