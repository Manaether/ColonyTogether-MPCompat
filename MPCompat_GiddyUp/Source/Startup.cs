using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_GiddyUp;

[StaticConstructorOnStartup]
public static class Startup
{
    private const string Id = "mpcompat.giddyup";
    private static readonly Guid TestedBuild = new("5c185ce6-0943-4e45-9265-c38c88500671");
    private static readonly ConditionalWeakTable<PawnKindDef, string[]> Keys = new();
    private static AccessTools.FieldRef<object, float> saved;
    private static AccessTools.FieldRef<object, Pawn> mountOf;
    private static AccessTools.FieldRef<Dictionary<string, float>> offsets;
    private static FieldInfo height;
    private static volatile bool ready;

    static Startup()
    {
        if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11) return;
        var record = AccessTools.TypeByName("GiddyUp.ExtendedPawnData");
        if (record == null || record.Module.ModuleVersionId != TestedBuild)
        {
            Log.Warning("[MPCompat_GiddyUp] Expected Giddy-Up 2 Continued 2.2.5. Rider display fix disabled for this build.");
            return;
        }

        var harmony = new Harmony(Id);
        try
        {
            Type Native(string name) => record.Assembly.GetType(name, true);
            height = AccessTools.DeclaredField(record, "drawOffset");
            saved = AccessTools.FieldRefAccess<object, float>(height);
            mountOf = AccessTools.FieldRefAccess<object, Pawn>(AccessTools.DeclaredField(record, "_mount"));
            offsets = AccessTools.StaticFieldRefAccess<Dictionary<string, float>>(
                AccessTools.DeclaredField(Native("GiddyUp.ModSettings_GiddyUp"), "offsetCache"));

            var targets = new[]
            {
                AccessTools.DeclaredMethod(Native("GiddyUpCore.Core.MountedRiderRenderNodeUtility"), "GetMountedRiderOffset"),
                AccessTools.DeclaredMethod(Native("GiddyUp.Harmony.Pawn_DrawTracker_DrawPos"), "DrawOffset"),
                AccessTools.DeclaredMethod(Native("GiddyUp.Harmony.Patch_DrawPawnGUIOverlay"), "OffsetLabel")
            };
            var rewrite = new HarmonyMethod(typeof(Startup), nameof(LocalReads));
            foreach (var target in targets) harmony.Patch(target, transpiler: rewrite);
            ready = true;
            MountedFootprint.Install(record.Assembly);
            Log.Message("[MPCompat_GiddyUp] Guest rider, draw position and name offsets enabled.");
        }
        catch (Exception ex)
        {
            ready = false;
            harmony.UnpatchAll(Id);
            Log.Error("[MPCompat_GiddyUp] Could not install rider display fix. " + ex);
        }
    }

    // Only the three visual readers use the substitute. Never change the serialized
    // field, the host's path calculations, or a mount/rider relationship.
    private static IEnumerable<CodeInstruction> LocalReads(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        int count = 0;
        var read = AccessTools.DeclaredMethod(typeof(Startup), nameof(DisplayHeight));
        foreach (var ins in instructions)
        {
            if (ins.LoadsField(height))
            {
                ins.opcode = OpCodes.Call;
                ins.operand = read;
                count++;
            }
            yield return ins;
        }
        if (count != (original.Name == "OffsetLabel" ? 1 : 2))
            throw new InvalidOperationException("Unexpected drawOffset reads in " + original.Name);
    }

    private static float DisplayHeight(object record)
    {
        float value = saved(record);
        if (!ready || !(value < 0f)) return value;
        var mount = mountOf(record);
        var kind = mount?.kindDef;
        var stages = kind?.lifeStages;
        if (stages == null) return value;
        int age = mount.ageTracker?.CurLifeStageIndex ?? 0;
        if ((uint)age >= (uint)stages.Count || stages[age]?.bodyGraphicData is not { } graphic) return value;

        // Giddy-Up TextureUtility.SetDrawOffset, specifically the zero-back-height
        // result from an empty headless texture read. Leave all other offsets alone.
        float size = graphic.drawSize.y;
        if (!(size > 1f) || value != -(size - 1f) / 2f || !Multiplayer.Available || !Multiplayer.InSession || Multiplayer.IsHost)
            return value;
        var cache = offsets();
        if (cache == null) return value;
        var keys = Keys.GetValue(kind, CreateKeys);
        if ((uint)age >= (uint)keys.Length || !cache.TryGetValue(keys[age], out float local)) return value;
        return local > 0f && float.IsFinite(local) ? local : value;
    }

    private static string[] CreateKeys(PawnKindDef kind)
    {
        var keys = new string[kind.lifeStages.Count];
        for (int i = 0; i < keys.Length; i++) keys[i] = kind.defName + "/" + i;
        return keys;
    }
}
