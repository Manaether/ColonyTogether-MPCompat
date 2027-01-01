using System;
using System.Collections.Generic;
using System.Linq;
using AdaptiveStorage;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

internal static class VehicleContents
{
    // Use a dedicated instance of ASF's native tab so ordinary storage and the
    // cabin shelf retain their own selection and controls.
    private static readonly Lazy<ContentsITab> Exterior = new(() => new ContentsITab());
    internal static ContentsITab Tab => Exterior.Value;

    [ThreadStatic] private static bool drawingExteriorRow;

    internal static void Install(Harmony h)
    {
        var type = typeof(ContentsITab);
        void Prefix(System.Reflection.MethodBase method, string prefix) =>
            h.Patch(method, prefix: new HarmonyMethod(typeof(VehicleContents), prefix));
        Prefix(AccessTools.PropertyGetter(type, nameof(ContentsITab.IsVisible)), nameof(Visibility));
        Prefix(AccessTools.PropertyGetter(type, nameof(ContentsITab.container)), nameof(Container));
        Prefix(AccessTools.PropertyGetter(type, "DisplaySlider"), nameof(Slider));
        Prefix(AccessTools.PropertyGetter(type, "CanRemoveThings"), nameof(Remove));
        Prefix(AccessTools.Method(type, "OnDropThing"), nameof(AllowNativeEject));
        Prefix(AccessTools.Method(type, "DrawForbidToggle"), nameof(Forbid));
        Prefix(AccessTools.DeclaredMethod(type, nameof(ContentsITab.SelectLater)), nameof(AllowSelect));
        h.Patch(AccessTools.DeclaredMethod(type, "DoThingRow", new[]
            { typeof(int), typeof(Thing), typeof(float), typeof(float), typeof(float).MakeByRefType(), typeof(Action<int>) }),
            prefix: new HarmonyMethod(typeof(VehicleContents), nameof(Row)),
            finalizer: new HarmonyMethod(typeof(VehicleContents), nameof(EndRow)));
    }

    internal static bool IsExterior(ContentsITab tab) =>
        Exterior.IsValueCreated && ReferenceEquals(tab, Tab);

    private static Pawn SelectedVehicle => Find.Selector?.SingleSelectedThing as Pawn;

    private static bool Visibility(ContentsITab __instance, ref bool __result)
    {
        if (!IsExterior(__instance)) return true;
        __result = CargoStorageTab.Shelf(SelectedVehicle) != null;
        return false;
    }

    private static bool Container(ContentsITab __instance, ref IList<Thing> __result)
    {
        if (!IsExterior(__instance)) return true;
        var vehicle = SelectedVehicle;
        __result = CargoStorageTab.Shelf(vehicle) is { } box ?
            CargoUnload.Goods(vehicle, box.Map).ToArray() : Array.Empty<Thing>();
        return false;
    }

    private static bool Slider(ContentsITab __instance, ref bool __result)
    {
        if (!IsExterior(__instance)) return true;
        __result = false;
        return false;
    }

    private static bool Remove(ContentsITab __instance, ref bool __result)
    {
        if (!IsExterior(__instance)) return true;
        var vehicle = SelectedVehicle;
        __result = CargoStorageTab.Shelf(vehicle) != null && CargoUnload.Parked(vehicle);
        return false;
    }

    private static bool AllowNativeEject(ContentsITab __instance) => !IsExterior(__instance);

    private static void Row(ContentsITab __instance, Thing __1, ref Action<int> __5, out bool __state)
    {
        __state = drawingExteriorRow;
        drawingExteriorRow = IsExterior(__instance);
        if (!drawingExteriorRow) return;

        var vehicle = SelectedVehicle;
        var box = CargoStorageTab.Shelf(vehicle);
        if (box == null) return;

        // ASF's exact-count dialog calls this delegate later. Capture the original
        // vehicle and stack count before the selection or its contents can change.
        int id = __1.thingIDNumber;
        int expected = __1.stackCount;
        var unload = new CargoUnload(vehicle, box);
        __5 = count => unload.Send(new[] { id, expected, count });
    }

    private static void EndRow(bool __state) => drawingExteriorRow = __state;

    private static bool AllowSelect(ContentsITab __instance, Thing __0) =>
        !IsExterior(__instance) || __0.Spawned;

    private static bool Forbid(Thing __0, ref Rect __1)
    {
        if (!drawingExteriorRow) return true;
        __1.width -= 24f;
        var comp = __0.TryGetComp<CompForbiddable>();
        Widgets.CheckboxDraw(__1.width, __1.y + (__1.height - 24f) / 2f, comp?.Forbidden != true, true);
        return false;
    }
}
