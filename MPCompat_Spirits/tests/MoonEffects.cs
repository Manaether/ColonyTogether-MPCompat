using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Sound;

static class MoonEffects
{
    internal static int Spawns;
    internal static Pawn Returned;
    internal static Map Destination;
    internal static IntVec3 Cell;
    internal static IncidentDef Moon;
    internal static IIncidentTarget IncidentTarget;
    internal static int MoonTick, SpawnTick;
    internal static UnityEngine.Color SpiritColor = default, SpiritColor2 = default;

    internal static void Install(Assembly red, Harmony h)
    {
        Moon = new IncidentDef
        {
            defName = "REDS_SpiritMoon",
            workerClass = typeof(IncidentWorker_MakeGameCondition)
        };
        Type defs = red.GetType("REDSpirit.REDS_DefOf", true);
        AccessTools.Field(defs, "REDS_SpiritMoon").SetValue(null, Moon);

        h.Patch(AccessTools.Method(typeof(IncidentWorker), nameof(IncidentWorker.TryExecute)),
            prefix: new HarmonyMethod(typeof(MoonEffects), nameof(RecordIncident)));
        Type component = red.GetType("REDSpirit.GameComponent_SpiritPawns", true);
        h.Patch(AccessTools.Method(component, nameof(GameComponent.ExposeData)),
            transpiler: new HarmonyMethod(typeof(MoonEffects), nameof(StubGraphics)));
        h.Patch(AccessTools.Method(component, nameof(GameComponent.GameComponentTick)),
            transpiler: new HarmonyMethod(typeof(MoonEffects), nameof(StubEffects)));
    }

    static bool RecordIncident(IncidentWorker __instance, IncidentParms __0, ref bool __result)
    {
        if (__instance.def != Moon)
            return true;

        IncidentTarget = __0.target;
        __result = true;
        return false;
    }

    // The test process has no Unity textures. Redirect the two colour fields only,
    // leaving the actual Scribe operations on the queue and timers in place.
    static IEnumerable<CodeInstruction> StubGraphics(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldsflda && instruction.operand is FieldInfo field &&
                field.DeclaringType.FullName == "REDSpirit.GraphicsCache" &&
                field.Name is "SpiritColor" or "SpiritColor2")
                instruction.operand = AccessTools.Field(typeof(MoonEffects), field.Name);
            yield return instruction;
        }
    }

    static int MoonDayTick(Map map)
    {
        MoonTick = Find.TickManager.TicksGame;
        return 45000;
    }

    static Thing RecordSpawn(Thing thing, IntVec3 cell, Map map, WipeMode wipeMode)
    {
        if (thing is not Pawn pawn || pawn.holdingOwner?.Remove(pawn) != true)
            throw new InvalidOperationException("The spirit return must remove a pawn from its holding queue.");

        Spawns++;
        SpawnTick = Find.TickManager.TicksGame;
        Returned = pawn;
        Destination = map;
        Cell = cell;
        return pawn;
    }

    static IEnumerable<CodeInstruction> StubEffects(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var dayTick = AccessTools.Method(typeof(GenLocalDate), nameof(GenLocalDate.DayTick), new[] { typeof(Map) });
        var spawn = AccessTools.Method(typeof(GenSpawn), nameof(GenSpawn.Spawn),
            new[] { typeof(Thing), typeof(IntVec3), typeof(Map), typeof(WipeMode) });
        var sound = AccessTools.Method(typeof(SoundStarter), nameof(SoundStarter.PlayOneShot),
            new[] { typeof(SoundDef), typeof(SoundInfo) });

        int dayTickIndex = code.FindIndex(i => i.Calls(dayTick));
        int spawnIndex = code.FindIndex(i => i.Calls(spawn));
        int soundIndex = code.FindIndex(spawnIndex + 1, i => i.Calls(sound));
        if (dayTickIndex < 0 || spawnIndex < 0 || soundIndex <= spawnIndex + 2 ||
            code[spawnIndex + 1].opcode != OpCodes.Pop ||
            !Equals(code[spawnIndex + 2].operand, "REDS_ReturnsLabel"))
            throw new InvalidOperationException("Unexpected REDSpirit moon spawn and notification instructions.");

        code[dayTickIndex].operand = AccessTools.Method(typeof(MoonEffects), nameof(MoonDayTick));
        code[spawnIndex].operand = AccessTools.Method(typeof(MoonEffects), nameof(RecordSpawn));
        // Omit the letter, flash and sound on the headless map. Keep branch
        // labels and let the native component finish resetting its timers.
        for (int i = spawnIndex + 2; i <= soundIndex; i++)
        {
            code[i].opcode = OpCodes.Nop;
            code[i].operand = null;
        }
        return code;
    }
}
