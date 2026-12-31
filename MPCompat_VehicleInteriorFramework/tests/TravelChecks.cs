using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using Verse;

internal static class TravelChecks
{
    private sealed class TestCabin(Map map) : MapComponent(map);

    private static Map FixtureMap(bool pocket, bool cabin)
    {
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        map.info = new MapInfo { isPocketMap = pocket };
        map.components = new List<MapComponent>();
        if (cabin) map.components.Add(new TestCabin(map));
        return map;
    }

    internal static void Run(Action<bool, string> check)
    {
        var vehicle = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        var otherVehicle = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        var pocket = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        var otherPocket = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));

        check(Travel.ValidLink(vehicle, pocket, pocket, vehicle, false), "same open pocket travels with its vehicle");
        check(!Travel.ValidLink(vehicle, pocket, otherPocket, vehicle, false), "replacement pocket fails travel identity check");
        check(!Travel.ValidLink(vehicle, pocket, null, vehicle, false), "detached pocket fails travel identity check");
        check(!Travel.ValidLink(vehicle, pocket, pocket, otherVehicle, false), "pocket assigned to a different vehicle blocks travel");
        check(!Travel.ValidLink(vehicle, pocket, pocket, vehicle, true), "closing pocket blocks travel");
        check(!Travel.ValidLink(vehicle, null, null, vehicle, false), "absent pocket is never a captured travel link");

        var exterior = FixtureMap(false, false);
        var otherExterior = FixtureMap(false, false);
        var linkedInterior = FixtureMap(true, true);
        var ordinaryPocket = FixtureMap(true, false);
        var maps = new List<Map> { exterior, linkedInterior, ordinaryPocket, otherExterior };
        check(Travel.WithoutInteriors(maps, typeof(TestCabin)).SequenceEqual(
                new[] { exterior, ordinaryPocket, otherExterior }) && maps.Count == 4,
            "tile lookup ignores only vehicle interiors and keeps the original game map list intact");

        var findMaps = AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps));
        var lookup = new[] { new CodeInstruction(OpCodes.Call, findMaps), new CodeInstruction(OpCodes.Ret) };
        var filtered = Travel.FilterTileLookups(lookup).ToArray();
        check(filtered.Length == 2 &&
            filtered[0].operand is System.Reflection.MethodInfo filter && filter.Name == "ExteriorMaps" &&
            filtered[1].opcode == OpCodes.Ret, "filter pocket maps only at the Walk the World tile lookup");

        var walkTravel = Type.GetType("MPCompat_WalkTheWorld.VehicleTravel, MPCompat_WalkTheWorld", false);
        if (walkTravel != null)
        {
            check(Travel.WalkMethods(walkTravel)?.Length == 5,
                "resolve Walk the World capture, recheck, caravan, edge and quest hooks");
            var tileMethods = Travel.TileMethods(walkTravel.Assembly);
            check(tileMethods?.Length == 5, "resolve Walk the World tile lookups for the supported routes");
            if (tileMethods != null)
                foreach (var target in tileMethods)
                {
                    var patched = Travel.FilterTileLookups(PatchProcessor.GetOriginalInstructions(target)).
                        ToArray();
                    check(!patched.Any(i => i.Calls(findMaps)), "route reads the filtered map list in " + target.Name);
                }
        }
    }
}
