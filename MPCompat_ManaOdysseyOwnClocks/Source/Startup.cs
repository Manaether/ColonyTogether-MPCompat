using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private static Func<ThingComp, float> getManaAt;
        private static Action<ThingComp, float> setManaAt;
        private static Func<ThingComp, int> getManaTick;
        private static Action<ThingComp, int> setManaTick;
        private static Func<ThingComp, float> getMaxMana;
        private static Func<ThingComp, float> getRegen;

        private static readonly MethodInfo FindTickManagerGetter = AccessTools.PropertyGetter(typeof(Find), nameof(Find.TickManager));
        private static readonly MethodInfo TicksGameGetter = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));
        private static readonly MethodInfo ClockNowForMethod = AccessTools.Method(typeof(ClockBridge), nameof(ClockBridge.NowFor), new[] { typeof(ThingComp) });

        static Startup()
        {
            Type compType = AccessTools.TypeByName("ManaOdyssey.CompManaCast");
            if (compType == null)
                return;

            try
            {
                if (CompactSpellIcons.Install(compType.Assembly))
                    Log.Message("[MPCompat_ManaOdysseyOwnClocks] Compact Mana spell artwork enabled for LFS Gizmos.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Compact spell artwork unavailable: " + ex.GetBaseException().Message);
            }
            try
            {
                if (ClusterSpellInput.Install(compType.Assembly))
                    Log.Message("[MPCompat_ManaOdysseyOwnClocks] Compact Mana spell right-click enabled for LFS Gizmos.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Compact spell right-click unavailable: " + ex.GetBaseException().Message);
            }
            ClockBridge.Init();
            AetherionTimers.Install(compType.Assembly);
            ColonySupport.Install(compType.Assembly);
            try
            {
                if (NativeSpells.Install(compType.Assembly))
                    Log.Message("[MPCompat_ManaOdysseyOwnClocks] Native ColonyTogether spell orders and visuals enabled for Mana Odyssey 1.0.5.1.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Native spell integration unavailable: " + ex.GetBaseException().Message);
            }

            AlliedCare.Install(compType.Assembly);
            try
            {
                if (SmartModes.Install(compType.Assembly))
                    Log.Message("[MPCompat_ManaOdysseyOwnClocks] SmartAutoCast 1.1.13 host controls and faction scopes enabled.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Disable SmartAutoCast in multiplayer. " + ex.GetBaseException().Message);
            }

            FieldInfo manaAtField = AccessTools.Field(compType, "manaAt");
            FieldInfo manaTickField = AccessTools.Field(compType, "manaTick");
            MethodInfo maxManaGetter = AccessTools.PropertyGetter(compType, "MaxMana");
            MethodInfo regenGetter = AccessTools.PropertyGetter(compType, "RegenPerSecond");
            MethodInfo manaGetter = AccessTools.PropertyGetter(compType, "Mana");
            MethodInfo setManaMethod = AccessTools.Method(compType, "SetMana", new[] { typeof(float) });
            MethodInfo exposeMethod = AccessTools.Method(compType, "PostExposeData", Type.EmptyTypes);
            MethodInfo cooldownLeftMethod = AccessTools.Method(compType, "CooldownLeft");
            MethodInfo hastenMethod = AccessTools.Method(compType, "Hasten");
            MethodInfo startCooldownMethod = AccessTools.Method(compType, "StartCooldown");

            if (manaAtField == null || manaTickField == null || maxManaGetter == null || regenGetter == null
                || manaGetter == null || setManaMethod == null || exposeMethod == null)
            {
                Log.Error("[MPCompat_ManaOdysseyOwnClocks] Expected ManaOdyssey.CompManaCast members are missing; hooks were not installed.");
                return;
            }

            getManaAt = BuildFieldGetter<float>(compType, manaAtField);
            setManaAt = BuildFieldSetter<float>(compType, manaAtField);
            getManaTick = BuildFieldGetter<int>(compType, manaTickField);
            setManaTick = BuildFieldSetter<int>(compType, manaTickField);
            getMaxMana = BuildPropertyGetter(compType, maxManaGetter);
            getRegen = BuildPropertyGetter(compType, regenGetter);

            var harmony = new Harmony("mpcompat.manaodyssey.ownclocks");

            harmony.Patch(manaGetter, prefix: new HarmonyMethod(typeof(Startup), nameof(GetMana_Prefix)));
            harmony.Patch(setManaMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(SetMana_Prefix)));
            harmony.Patch(
                exposeMethod,
                postfix: new HarmonyMethod(typeof(Startup), nameof(PostExposeData_Postfix)),
                transpiler: new HarmonyMethod(typeof(Startup), nameof(ReplaceTicksGame_Transpiler)));

            var transpiler = new HarmonyMethod(typeof(Startup), nameof(ReplaceTicksGame_Transpiler));
            if (cooldownLeftMethod != null) harmony.Patch(cooldownLeftMethod, transpiler: transpiler);
            if (hastenMethod != null) harmony.Patch(hastenMethod, transpiler: transpiler);
            if (startCooldownMethod != null) harmony.Patch(startCooldownMethod, transpiler: transpiler);

            Log.Message($"[MPCompat_ManaOdysseyOwnClocks] CompManaCast OwnClocks hooks installed (clockBridge={(ClockBridge.HasClocksBridge ? "on" : "clamp-only")}).");
        }

        private static bool GetMana_Prefix(ThingComp __instance, ref float __result)
        {
            float max = getMaxMana(__instance);
            if (max <= 0f)
            {
                __result = 0f;
                return false;
            }

            float at = getManaAt(__instance);
            if (at >= max || float.IsNaN(at) || float.IsInfinity(at))
            {
                __result = max;
                return false;
            }

            if (at < 0f) at = 0f;

            int now = ClockBridge.NowFor(__instance);
            int tick = getManaTick(__instance);
            int elapsed = now > tick ? now - tick : 0;
            float regen = Mathf.Max(0f, getRegen(__instance));
            __result = Mathf.Clamp(at + regen * elapsed / 60f, 0f, max);
            return false;
        }

        private static bool SetMana_Prefix(ThingComp __instance, float value)
        {
            float max = Mathf.Max(0f, getMaxMana(__instance));
            setManaAt(__instance, Mathf.Clamp(value, 0f, max));
            setManaTick(__instance, ClockBridge.NowFor(__instance));
            return false;
        }

        private static void PostExposeData_Postfix(ThingComp __instance)
        {
            if (Scribe.mode != LoadSaveMode.PostLoadInit || ClockBridge.IsClient)
                return;

            float max = Mathf.Max(0f, getMaxMana(__instance));
            float at = getManaAt(__instance);
            if (float.IsNaN(at) || float.IsInfinity(at))
            {
                setManaAt(__instance, max);
                return;
            }

            if (at < 0f)
            {
                at = 0f;
                setManaAt(__instance, 0f);
            }

            if (at < max)
            {
                int now = ClockBridge.NowFor(__instance);
                if (getManaTick(__instance) > now)
                    setManaTick(__instance, now);
            }
        }

        private static IEnumerable<CodeInstruction> ReplaceTicksGame_Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var matcher = new CodeMatcher(instructions);
            int replaced = 0;

            while (true)
            {
                matcher.MatchStartForward(
                    new CodeMatch(OpCodes.Call, FindTickManagerGetter),
                    new CodeMatch(OpCodes.Callvirt, TicksGameGetter));

                if (matcher.IsInvalid)
                    break;

                matcher.Instruction.opcode = OpCodes.Ldarg_0;
                matcher.Instruction.operand = null;
                matcher.Advance(1);
                matcher.Instruction.opcode = OpCodes.Call;
                matcher.Instruction.operand = ClockNowForMethod;
                matcher.Advance(1);
                replaced++;
            }

            if (replaced == 0)
            {
                Log.Error($"[MPCompat_ManaOdysseyOwnClocks] Transpiler found no Find.TickManager.TicksGame calls in {original?.DeclaringType?.FullName}.{original?.Name}.");
                return instructions;
            }

            return matcher.InstructionEnumeration();
        }

        private static Func<ThingComp, T> BuildFieldGetter<T>(Type compType, FieldInfo field)
        {
            var dm = new DynamicMethod(
                $"MO_OC_Get_{field.Name}",
                typeof(T),
                new[] { typeof(ThingComp) },
                compType,
                skipVisibility: true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, compType);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<ThingComp, T>)dm.CreateDelegate(typeof(Func<ThingComp, T>));
        }

        private static Action<ThingComp, T> BuildFieldSetter<T>(Type compType, FieldInfo field)
        {
            var dm = new DynamicMethod(
                $"MO_OC_Set_{field.Name}",
                typeof(void),
                new[] { typeof(ThingComp), typeof(T) },
                compType,
                skipVisibility: true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, compType);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, field);
            il.Emit(OpCodes.Ret);
            return (Action<ThingComp, T>)dm.CreateDelegate(typeof(Action<ThingComp, T>));
        }

        private static Func<ThingComp, float> BuildPropertyGetter(Type compType, MethodInfo getter)
        {
            var dm = new DynamicMethod(
                $"MO_OC_Call_{getter.Name}",
                typeof(float),
                new[] { typeof(ThingComp) },
                compType,
                skipVisibility: true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, compType);
            il.Emit(OpCodes.Callvirt, getter);
            il.Emit(OpCodes.Ret);
            return (Func<ThingComp, float>)dm.CreateDelegate(typeof(Func<ThingComp, float>));
        }
    }
}
