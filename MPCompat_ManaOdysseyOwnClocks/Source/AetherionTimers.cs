using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks;

// CT shifts stamps in the pawn graph and some Thing-keyed dictionaries.
// Neither Timber's int-keyed game component nor Sap's weak table is in that graph.
internal static class AetherionTimers
{
    private const string Owner = "mpcompat.manaodyssey.ownclocks.aetheriontimers";
    private const string Prefix = "Aetherion.ManaOdysseyRebalance.";
    private static FieldInfo movedThings, caster, readyAt, lastHeal;
    private static MethodInfo cooldowns, timberNow, tryGetPatient, patientSeconds;
    private static object patients;
    // Sap reserves every negative LastHeal value for "never". Preserve the
    // part before tick zero separately, leaving the original stamp readable by older versions.
    private static readonly ConditionalWeakTable<Pawn, StrongBox<int>> beforeZero = new();

    internal static void Install(Assembly mana)
    {
        if (!ClockBridge.HasClocksBridge) return;
        var harmony = new Harmony(Owner);
        try
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies();
            var resources = loaded.SingleOrDefault(a => a.GetName().Name == "Aetherion.ManaOdysseyResources");
            var nutrition = loaded.SingleOrDefault(a => a.GetName().Name == "Aetherion.ManaOdysseyNutrition");
            // Spell Balance defers to legacy Resources if both are active.
            var timber = (resources ?? nutrition)?.GetType(Prefix + "Resources.TimberCooldowns");
            var sap = nutrition?.GetType(Prefix + "Nutrition.SapPatientRecovery");
            if (timber == null && sap == null) return;

            var ct = loaded.SingleOrDefault(a => a.GetName().Name == "ColonyTogether.Prototype"
                && a.ManifestModule.ModuleVersionId == new Guid("d7ff6516-be96-42a1-aa41-2d23a7f4eb62"));
            if (ct == null) throw new InvalidOperationException("Unsupported ColonyTogether build.");
            var tables = ct.GetType("ColonyTogether.ColonyClockModTables", true);
            var walk = ct.GetType("ColonyTogether.ColonyClockModTables+Walk", true);
            movedThings = Field(walk, "Things", typeof(HashSet<Thing>));
            var shift = AccessTools.DeclaredMethod(tables, "Shift", new[] { walk, typeof(int) });
            if (shift?.ReturnType != typeof(int)) throw new MissingMethodException("Missing CT clock shift.");

            if (timber != null)
            {
                var api = timber.Assembly.GetType(Prefix + "Resources.Timber", true);
                var run = mana.GetType("ManaOdyssey.SpellRun", true);
                caster = Field(run, "caster", typeof(Pawn));
                readyAt = Field(timber, "readyAt", typeof(Dictionary<int, int>));
                cooldowns = AccessTools.PropertyGetter(api, "Cooldowns");
                timberNow = AccessTools.PropertyGetter(api, "Now");
                if (cooldowns?.ReturnType != timber || timberNow?.ReturnType != typeof(int))
                    throw new MissingMemberException("Unexpected Timber clock API.");
                void Patch(string method, string prefix, params Type[] args) =>
                    harmony.Patch(AccessTools.DeclaredMethod(timber, method, args),
                        prefix: new HarmonyMethod(typeof(AetherionTimers), prefix));
                Patch("Remaining", nameof(ReadTime), typeof(Pawn), typeof(int));
                Patch("TryReserve", nameof(CastTime), run, typeof(int));
                Patch("TryHarvest", nameof(CastTime), run, typeof(int), typeof(Func<bool>));
                harmony.Patch(AccessTools.DeclaredMethod(timber, "GameComponentTick", Type.EmptyTypes),
                    transpiler: new HarmonyMethod(typeof(AetherionTimers), nameof(CleanupClock)));
            }
            if (sap != null)
            {
                var recovery = sap.GetNestedType("Recovery", BindingFlags.NonPublic);
                var table = typeof(ConditionalWeakTable<,>).MakeGenericType(typeof(Pawn), recovery);
                patients = Field(sap, "Patients", table).GetValue(null);
                tryGetPatient = table.GetMethod("TryGetValue");
                lastHeal = Field(recovery, "LastHeal", typeof(int));
                patientSeconds = AccessTools.PropertyGetter(sap.Assembly.GetType(Prefix + "Nutrition.Options", true), "PatientSeconds");
                if (patients == null || tryGetPatient == null || patientSeconds?.ReturnType != typeof(int))
                    throw new MissingMemberException("Unexpected Healing Sap clock API.");
                harmony.Patch(AccessTools.DeclaredMethod(sap, "TryUse", new[] { typeof(Pawn) }),
                    transpiler: new HarmonyMethod(typeof(AetherionTimers), nameof(PatientClock)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData)),
                    postfix: new HarmonyMethod(typeof(AetherionTimers), nameof(ExposePatientOffset)));
            }
            harmony.Patch(shift, postfix: new HarmonyMethod(typeof(AetherionTimers), nameof(Shift)));
            Log.Message("[MPCompat_ManaOdysseyOwnClocks] Aetherion clock transfers enabled (Timber=" +
                (timber != null) + ", Healing Sap=" + (sap != null) + ").");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(Owner);
            Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Aetherion timers unavailable for separate clocks. " +
                ex.GetBaseException().Message);
        }
    }

    private static FieldInfo Field(Type type, string name, Type expected)
    {
        var field = AccessTools.Field(type, name);
        if (field?.FieldType != expected) throw new MissingFieldException(type.FullName, name);
        return field;
    }

    private static void ReadTime(Pawn __0, ref int __1)
    {
        if (Multiplayer.InSession && __0 != null) __1 = ClockBridge.NowForThing(__0);
    }

    private static void CastTime(object __0, ref int __1)
    {
        if (Multiplayer.InSession && __0 != null) ReadTime(caster.GetValue(__0) as Pawn, ref __1);
    }

    private static IEnumerable<CodeInstruction> PatientClock(IEnumerable<CodeInstruction> instructions)
    {
        var ticks = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));
        int matches = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (!instruction.Calls(ticks)) continue;
            matches++;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return CodeInstruction.Call(typeof(AetherionTimers), nameof(PatientNow));
        }
        if (matches != 1) throw new InvalidOperationException("Unexpected Healing Sap timer.");
    }

    // A transfer can place the last treatment before the destination map's tick zero.
    // Only that case needs extra data. Scribe may load the pawn before the network session.
    private static void ExposePatientOffset(Pawn __instance)
    {
        const string key = "mpcompatManaSapBeforeZero";
        if (Scribe.mode == LoadSaveMode.Saving && beforeZero.TryGetValue(__instance, out var stamp))
        {
            int value = stamp.Value;
            Scribe_Values.Look(ref value, key, 0);
        }
        else if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            int value = 0;
            Scribe_Values.Look(ref value, key, 0);
            beforeZero.Remove(__instance);
            if (value < 0) beforeZero.Add(__instance, new StrongBox<int>(value));
        }
    }

    private static int PatientNow(int now, Pawn patient)
    {
        if (!Multiplayer.InSession) return now;
        now = ClockBridge.NowForThing(patient);
        if (Multiplayer.IsHost && beforeZero.TryGetValue(patient, out var stamp) &&
            (long)now >= stamp.Value + PatientInterval)
        {
            beforeZero.Remove(patient);
            var recovery = PatientRecord(patient);
            if (recovery != null && (int)lastHeal.GetValue(recovery) == 0) lastHeal.SetValue(recovery, -1);
        }
        return now;
    }

    private static long PatientInterval => Math.Max(1L, (int)patientSeconds.Invoke(null, null) * 60L);

    private static object PatientRecord(Pawn pawn)
    {
        object[] args = { pawn, null };
        return (bool)tryGetPatient.Invoke(patients, args) ? args[1] : null;
    }

    private static IEnumerable<CodeInstruction> CleanupClock(IEnumerable<CodeInstruction> instructions)
    {
        int matches = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (!instruction.Calls(timberNow)) continue;
            matches++;
            yield return CodeInstruction.Call(typeof(AetherionTimers), nameof(CleanupNow));
        }
        if (matches != 1) throw new InvalidOperationException("Unexpected Timber cleanup.");
    }

    private static int CleanupNow(int now)
    {
        if (now % GenDate.TicksPerDay != 0 || !Multiplayer.InSession) return now;
        if (!Multiplayer.IsHost) return -1;
        if (!ClockBridge.HostClocks) return now;
        // Keep Aetherion's daily sweep and pending-cast rules. Only compare with
        // a midnight reached by every clock, including any paused colony.
        int earliest = ClockBridge.EarliestTick(now);
        return earliest - earliest % GenDate.TicksPerDay;
    }

    private static void Shift(object __0, int __1)
    {
        int delta = __1;
        if (delta == 0 || !ClockBridge.HostClocks) return;
        try
        {
            var component = cooldowns?.Invoke(null, null);
            var deadlines = component == null ? null : (Dictionary<int, int>)readyAt.GetValue(component);
            foreach (Thing thing in (HashSet<Thing>)movedThings.GetValue(__0))
            {
                if (thing is not Pawn pawn) continue;
                int id = pawn.thingIDNumber;
                if (deadlines != null && deadlines.TryGetValue(id, out int end))
                    deadlines[id] = (int)Math.Clamp((long)end + delta, 0, int.MaxValue);

                if (patients == null) continue;
                var recovery = PatientRecord(pawn);
                if (recovery == null) continue;
                int previous = (int)lastHeal.GetValue(recovery);
                if (previous < 0) continue;
                if (beforeZero.TryGetValue(pawn, out var earlier))
                {
                    if (previous == 0) previous = earlier.Value;
                    beforeZero.Remove(pawn);
                }
                long stamp = (long)previous + delta;
                if (stamp < 0)
                {
                    if (stamp + PatientInterval <= 0) stamp = -1;
                    else
                    {
                        beforeZero.Add(pawn, new StrongBox<int>((int)stamp));
                        stamp = 0;
                    }
                }
                lastHeal.SetValue(recovery, (int)Math.Min(int.MaxValue, stamp));
            }
        }
        catch (Exception ex)
        {
            Log.ErrorOnce("[MPCompat_ManaOdysseyOwnClocks] Aetherion timer transfer failed. " +
                ex.GetBaseException().Message, 0x4D4F4304);
        }
    }
}
