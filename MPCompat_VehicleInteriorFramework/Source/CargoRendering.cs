using System;
using AdaptiveStorage;
using HarmonyLib;

namespace MPCompat_VehicleInteriorFramework;

public sealed partial class CargoBox
{
    private static void InstallRendering(Harmony harmony)
    {
        var rebuild = AccessTools.DeclaredMethod(typeof(StorageRenderer), "UpdateBuildingGraphics");
        if (rebuild == null)
            throw new MissingMethodException(typeof(StorageRenderer).FullName, "UpdateBuildingGraphics");
        harmony.Patch(rebuild, prefix: new HarmonyMethod(typeof(CargoBox), nameof(AllowBuildingGraphicsRebuild)));
    }

    private static bool AllowBuildingGraphicsRebuild(StorageRenderer __instance)
    {
        if (__instance.Parent is not CargoBox || __instance.CurrentGraphic != null)
            return true;

        // Restyling can dirty ASF's layers even when the box uses its base building graphic.
        // Leave print and draw to ASF's existing fallback, which needs no storage graphic worker.
        __instance.BuildingGraphicsDirty = false;
        return false;
    }
}
