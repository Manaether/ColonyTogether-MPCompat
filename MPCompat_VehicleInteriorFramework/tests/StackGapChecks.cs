using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using Verse;

internal static class StackGapChecks
{
    private static CargoBox box;
    private static Pawn vehicle;
    private static bool Select(ref object __result) { __result = vehicle; return false; }
    private static bool Shelf(ref CargoBox __result) { __result = box; return false; }
    private static Thing held;
    private static bool Items(ref IEnumerable<Thing> __result) { __result = new[] { held }; return false; }
    private static bool Active(ref bool __result) { __result = true; return false; }
    internal static void Run(Harmony h, Action<bool,string> check)
    {
        Type Gap(string name) => Bridge.Assembly("StackGap").GetType("StorageUpperBound." + name, true);
        Type integration = Bridge.Vif("VehicleInteriorFramework.ConnectedMaps.StackGapCompatibility");
        AccessTools.Method(integration, "Apply").Invoke(null, new object[] { h });
        check(AccessTools.Field(integration, "installed").GetValue(null) is true &&
            Harmony.GetPatchInfo(AccessTools.Method(Gap("HaulingUtility"), "TryGetHaulingDestination"))
                ?.Owners.Contains(h.Id) == true, "VIF recognizes Stack gap for connected hauling");
        var getter = AccessTools.PropertyGetter(typeof(ITab), "SelObject");
        var resolve = AccessTools.Method(typeof(CargoStorageTab), nameof(CargoStorageTab.Shelf));
        var proxy = Gap("PatchFillTab");
        var selected = AccessTools.Field(proxy, "CatchedSettings");
        vehicle = (Pawn)RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn"));
        vehicle.def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
        AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(vehicle, new List<ThingComp>());
        box = (CargoBox)RuntimeHelpers.GetUninitializedObject(typeof(CargoBox));
        var settings = new StorageSettings();
        AccessTools.Field(typeof(Building_Storage), "settings").SetValue(box, settings);
        h.Patch(getter, prefix: new HarmonyMethod(typeof(StackGapChecks), nameof(Select)));
        h.Patch(resolve, prefix: new HarmonyMethod(typeof(StackGapChecks), nameof(Shelf)));
        try
        {
            var tab = vehicle.GetInspectTabs().OfType<ITab_Storage>().Single();
            AccessTools.Method(proxy, "Prefix").Invoke(null, new object[] { tab });
            check(ReferenceEquals(selected.GetValue(null), settings) &&
                ReferenceEquals(AccessTools.Field(proxy, "CatchedIStoreSettingsParent").GetValue(null), box),
                "Stack gap resolves the exterior Storage tab to the actual cabin shelf");
            AccessTools.Method(proxy, "Postfix").Invoke(null, null);
            check(selected.GetValue(null) == null, "Stack gap clears the vehicle selection after drawing");
        }
        finally
        {
            foreach (var m in new[] { getter, resolve }) h.Unpatch(m, HarmonyPatchType.Prefix, h.Id);
        }

        var expose = AccessTools.Method(typeof(StorageSettings), "ExposeData");
        h.Patch(expose, postfix: new HarmonyMethod(Gap("StorageSettings_ExposeData"), "ExposeData"));
        var lookup = AccessTools.Method(Gap("StorageManager"), "Get");
        var def = new ThingDef { defName = "ProbeCargo", category = ThingCategory.Item, stackLimit = 75 };
        DefDatabase<ThingDef>.Add(def);
        var data = lookup.Invoke(null, new object[] { settings });
        AccessTools.Method(Gap("StackGapData"), "SetLimitFor").Invoke(data, new object[] { def, 12 });
        var capture = AccessTools.Method(Bridge.Ct("GenericCapture"), "Exposable");
        string xml = (string)capture.Invoke(null, new object[] { settings, "saveable" });
        check(xml.Contains("<stackGap>") && xml.Contains(def.defName) && xml.Contains(">12<"),
            "CT generic storage capture includes the Stack gap per-item limit");
        var hostSettings = new StorageSettings();
        AccessTools.Method(Bridge.Ct("GenericInput"), "HostLoadInPlace")
            .Invoke(null, new object[] { hostSettings, xml, false, null, null, null });
        var restored = lookup.Invoke(null, new object[] { hostSettings });
        var values = (int[])AccessTools.Method(Gap("StackGapData"), "AllItemValues").Invoke(restored, null);
        check(values.SequenceEqual(new[] { 12 }), "CT host applies Stack gap item limits from XML");
        var group = (SlotGroup)RuntimeHelpers.GetUninitializedObject(typeof(SlotGroup));
        AccessTools.Field(typeof(Building_Storage), "slotGroup").SetValue(box, group);
        var items = AccessTools.PropertyGetter(typeof(SlotGroup), nameof(SlotGroup.HeldThings));
        var active = AccessTools.PropertyGetter(typeof(Bridge), "Active");
        var host = AccessTools.PropertyGetter(typeof(Bridge), "Host");
        var relic = AccessTools.Method(typeof(ReliquaryUtility), nameof(ReliquaryUtility.IsRelic), new[] { typeof(Thing) });
        h.Patch(relic, prefix: new HarmonyMethod(typeof(ProbeSession), nameof(ProbeSession.Off)));
        h.Patch(items, prefix: new HarmonyMethod(typeof(StackGapChecks), nameof(Items)));
        h.Patch(active, prefix: new HarmonyMethod(typeof(StackGapChecks), nameof(Active)));
        h.Patch(host, prefix: new HarmonyMethod(typeof(ProbeSession), nameof(ProbeSession.Off)));
        try
        {
            var incoming = new Thing { def = def, stackCount = 50 };
            held = new Thing { def = def, stackCount = 7 };
            check(StackGap.Fits(box, incoming) == 5, "Stack gap keeps surplus cargo in inventory");
            held.stackCount = 12;
            check(StackGap.Fits(box, incoming) == 0, "Stack gap stops refill when the shelf is full");
            var eject = AccessTools.Method(Gap("PatchHelper"), "CascadeEject");
            var guard = Harmony.GetPatchInfo(eject).Prefixes.Single(p => p.owner == Startup.Id);
            check(guard.PatchMethod.Invoke(null, null) is false, "Stack gap guest cannot eject real stacks locally");
        }
        finally
        {
            foreach (var m in new[] { items, active, host, relic }) h.Unpatch(m, HarmonyPatchType.Prefix, h.Id);
        }
    }
}
