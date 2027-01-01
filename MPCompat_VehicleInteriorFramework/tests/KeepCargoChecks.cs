using System.Collections;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using Verse;

internal static class KeepCargoChecks
{
    // Let the installed VIF prefix run through the same Harmony wrapper as a
    // route change, without running RimWorld's map-dependent UI calculations.
    private static bool SkipDialogBody() => false;

    internal static void Run(Action<bool,string> check)
    {
        check(Harmony.GetPatchInfo(AccessTools.DeclaredMethod(typeof(Dialog_FormCaravan), "DoWindowContents"))
            ?.Prefixes.Any(p => p.owner == Startup.Id) == true, "Keep existing cargo appears on caravan drafts");
        var native = Bridge.Vif("VehicleInteriorFramework.InteriorCaravanSelection");
        var dialog = (Dialog_FormCaravan)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_FormCaravan));
        var states = AccessTools.Field(native, "SelectionStates").GetValue(null);
        var state = AccessTools.Method(states.GetType(), "GetOrCreateValue").Invoke(states, new object[]{dialog});
        var owners = (IDictionary)AccessTools.Field(state.GetType(), "owners").GetValue(state);
        var changed = AccessTools.DeclaredMethod(typeof(Dialog_FormCaravan), "Notify_TransferablesChanged");
        var h = new Harmony("isolated.interior.cargo");
        h.Patch(changed, prefix: new HarmonyMethod(native, "SelectVehicleContents"));
        h.Patch(changed, prefix: new HarmonyMethod(typeof(KeepCargoChecks), nameof(SkipDialogBody)) { priority = Priority.Last });
        void Select() => KeepCargo.Notify(dialog);
        void Set(bool value) => KeepCargo.Set(dialog, value);
        Pawn Vehicle(int id)
        {
            var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn"));
            pawn.thingIDNumber = id;
            pawn.def = new ThingDef { category = ThingCategory.Pawn };
            pawn.stackCount = 1;
            return pawn;
        }
        TransferableOneWay Row(params Thing[] items)
        {
            var row = new TransferableOneWay();
            row.things.AddRange(items);
            return row;
        }
        var a = Vehicle(81);
        var b = Vehicle(82);
        var rider = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        rider.def = new ThingDef { category = ThingCategory.Pawn };
        rider.thingIDNumber = 83;
        rider.stackCount = 1;
        var food = new ThingDef { category = ThingCategory.Item, defName = "MealSimple" };
        Thing Stack(int id, int count) => new Thing { def=food, thingIDNumber=id, stackCount=count };
        var first = Stack(91, 6);
        var second = Stack(92, 3);
        owners[first] = a;
        owners[second] = b;
        owners[rider] = a;
        var cargo = Row(first, second, Stack(93,20));
        var other = Row(Stack(94,8));
        var passenger = Row(rider);
        var left = Row(a);
        var right = Row(b);
        dialog.transferables = new() {left, right, passenger, cargo, other};
        cargo.AdjustTo(4);
        other.AdjustTo(2);
        left.AdjustTo(1);
        Select();
        Select();
        check(cargo.CountToTransfer == 10 && passenger.CountToTransfer == 1, "default adds selected cargo once plus exterior picks and crew");
        Set(false);
        Set(false);
        check(cargo.CountToTransfer == 4 && passenger.CountToTransfer == 1 && other.CountToTransfer == 2,
            "off removes only the selected vehicle contribution once");
        right.AdjustTo(1);
        left.AdjustTo(0);
        Select();
        check(cargo.CountToTransfer == 4 && passenger.CountToTransfer == 0, "off keeps native crew changes and skips cargo deltas");
        left.AdjustTo(1);
        Select();
        Set(true);
        Set(true);
        check(cargo.CountToTransfer == 13 && passenger.CountToTransfer == 1, "re-enable counts both vehicles once");
        cargo.AdjustTo(5);
        Select();
        check(cargo.CountToTransfer == 5, "a manual reduction survives a repeated selection notification");
        void Supplies(int suggested, int retained)
        {
            var supply = Activator.CreateInstance(AccessTools.Inner(native, "SupplySelectionState"), true);
            AccessTools.Field(supply.GetType(), "rows").SetValue(supply, dialog.transferables);
            var candidate = Row(first,second);
            candidate.AdjustTo(suggested);
            ((IDictionary)AccessTools.Field(supply.GetType(), "candidates").GetValue(supply))[cargo] = candidate;
            ((IDictionary)AccessTools.Field(supply.GetType(), "retained").GetValue(supply))[cargo] = retained;
            dialog.transferables = new();
            object[] args = {dialog, supply, null, false, false};
            AccessTools.Method(native, "RestoreTravelSupplies").Invoke(null,args);
            check(dialog.transferables.Contains(cargo) && args[3] is true && args[4] is true, "VIF restores original rows and invalidates mass and food");
        }
        Supplies(2,9);
        check(cargo.CountToTransfer == 9, "automatic supply planning keeps onboard minimum by default");
        Set(false);
        Supplies(2,9);
        check(cargo.CountToTransfer == 2, "off permits the automatic suggestion below onboard amount");
        cargo.AdjustTo(27);
        Set(true);
        check(cargo.CountToTransfer == 29, "adding cargo never exceeds the available row");
        Set(false);
        cargo.AdjustTo(1);
        right.AdjustTo(0);
        Select();
        Set(true);
        check(cargo.CountToTransfer == 7, "re-enable after deselecting a vehicle ignores its cargo");
        Set(false);
        var next = (Dialog_FormCaravan)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_FormCaravan));
        check(KeepCargo.Enabled(next),
            "a fresh dialog defaults on even if the previous one opted out");
        h.UnpatchAll(h.Id);
    }
}
