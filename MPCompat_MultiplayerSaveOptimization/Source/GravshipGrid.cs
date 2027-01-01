using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace MPCompat_MultiplayerSaveOptimization;

internal static class GravshipGrid
{
    private const string AssemblyName = "VanillaGravshipExpanded";
    private const string GridLabel = "vacBarrierColorGrid";
    private static readonly Guid VerifiedModule = new("ff245636-2536-4ac5-8d2a-6bc52c05d7d2");
    private static FieldInfo baseColor;

    internal static void Install(Harmony harmony)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(candidate => candidate.GetName().Name == AssemblyName);
        if (assembly?.ManifestModule.ModuleVersionId != VerifiedModule) return;

        var component = assembly.GetType(AssemblyName + ".MaintenanceAndDeterioration_MapComponent");
        var expose = component?.GetMethod(nameof(MapComponent.ExposeData), Type.EmptyTypes);
        var color = assembly.GetType(AssemblyName + ".VacBarrierRoofUtility")?.GetField("BaseColor");
        if (expose == null || expose.DeclaringType != component || color?.FieldType != typeof(Color) ||
            !color.IsStatic || !color.IsInitOnly) return;

        baseColor = color;
        try
        {
            harmony.Patch(expose, transpiler: new HarmonyMethod(typeof(GravshipGrid), nameof(ReplaceGridLook)));
        }
        catch (Exception error)
        {
            Log.Warning("[MPCompat_MultiplayerSaveOptimization] Optional Gravship grid patch unavailable. " + error.Message);
        }
    }

    private static IEnumerable<CodeInstruction> ReplaceGridLook(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var code = instructions.ToList();
        var grid = AccessTools.DeclaredField(original.DeclaringType, GridLabel);
        var empty = typeof(Array).GetMethod(nameof(Array.Empty)).MakeGenericMethod(typeof(object));
        var matches = Enumerable.Range(5, Math.Max(0, code.Count - 5)).Where(i =>
            code[i - 5].opcode == OpCodes.Ldarg_0 &&
            code[i - 4].opcode == OpCodes.Ldflda && Equals(code[i - 4].operand, grid) &&
            code[i - 3].opcode == OpCodes.Ldstr && Equals(code[i - 3].operand, GridLabel) &&
            code[i - 2].opcode == OpCodes.Ldc_I4_1 &&
            code[i - 1].Calls(empty) &&
            code[i].opcode == OpCodes.Call && code[i].operand is MethodInfo method &&
            method.DeclaringType == typeof(Scribe_Collections) && method.Name == nameof(Scribe_Collections.Look) &&
            method.IsGenericMethod && method.GetGenericArguments().SequenceEqual(new[] { typeof(Color) }) &&
            method.ReturnType == typeof(void) &&
            method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(
                new[] { typeof(List<Color>).MakeByRefType(), typeof(string), typeof(LookMode), typeof(object[]) }))
            .ToArray();

        if (matches.Length != 1) return code;
        int index = matches[0];
        if (code[index].labels.Count != 0 || code[index].blocks.Count != 0) return code;

        code.Insert(index, new CodeInstruction(OpCodes.Ldarg_0));
        code[index + 1] = new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(GravshipGrid), nameof(Look)));
        return code;
    }

    private static void Look(ref List<Color> grid, string label, LookMode mode, object[] constructorArgs, MapComponent component)
    {
        if (SaveScope.Active && Scribe.mode == LoadSaveMode.Saving && component.map?.cellIndices is CellIndices indices &&
            grid != null && grid.Count == indices.NumGridCells && TryGetBaseColor(out var color) &&
            IsDefaultGrid(grid, indices.NumGridCells, color)) return;

        Scribe_Collections.Look(ref grid, label, mode, constructorArgs);
    }

    private static bool TryGetBaseColor(out Color color)
    {
        try
        {
            color = (Color)baseColor.GetValue(null);
            return true;
        }
        catch (Exception)
        {
            color = default;
            return false;
        }
    }

    internal static bool IsDefaultGrid(List<Color> grid, int cellCount, Color color)
    {
        if (grid == null || cellCount <= 0 || grid.Count != cellCount ||
            !float.IsFinite(color.r) || !float.IsFinite(color.g) ||
            !float.IsFinite(color.b) || !float.IsFinite(color.a)) return false;

        foreach (var cell in grid)
            if (cell.r != color.r || cell.g != color.g || cell.b != color.b || cell.a != color.a) return false;

        return true;
    }
}
