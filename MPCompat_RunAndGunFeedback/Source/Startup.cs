using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_RunAndGunFeedback
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.runandgun.feedback";
        private const int ExistingActionVersion = 1;
        private static readonly PendingLedger Ledger = new PendingLedger();
        private sealed class Owner { internal Pawn Pawn; }
        private sealed class DrawState
        {
            internal Func<bool> Active;
            internal string Description;
        }
        private static readonly ConditionalWeakTable<Command_Toggle, Owner> Owners = new();
        private static FieldInfo actionIdField;
        private static PropertyInfo enabledProperty;
        private static Type compType;
        private static Assembly officialAssembly;

        static Startup()
        {
            if (!Multiplayer.Available || !Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)))
                return;
            var official = AccessTools.TypeByName("RunAndGunMultiplayer.Startup");
            compType = AccessTools.TypeByName("RunAndGun.CompRunAndGun");
            if (official == null || compType == null) return;
            officialAssembly = official.Assembly;
            actionIdField = AccessTools.Field(official, "action");
            enabledProperty = AccessTools.Property(compType, "isEnabled");
            var request = AccessTools.Method(official, "RequestToggle", new[] { typeof(Pawn) });
            var buttons = AccessTools.Method(official, "Buttons", new[] { typeof(IEnumerable<Gizmo>), typeof(Pawn) });
            var draw = AccessTools.Method(typeof(Command_Toggle), "GizmoOnGUI",
                new[] { typeof(Vector2), typeof(float), typeof(GizmoRenderParms) });
            if (actionIdField?.FieldType != typeof(string) || !actionIdField.IsStatic ||
                enabledProperty?.PropertyType != typeof(bool) || enabledProperty.GetMethod == null ||
                request == null || request.ReturnType != typeof(void) || !request.IsStatic ||
                buttons == null || buttons.ReturnType != typeof(IEnumerable<Gizmo>) || !buttons.IsStatic ||
                draw == null)
            {
                Log.Warning("[MPCompat_RunAndGunFeedback] Official compatibility members changed; no hooks installed.");
                return;
            }

            var harmony = new Harmony(HarmonyId);
            try
            {
                if (!SameRequestContract(request, actionIdField))
                {
                    Log.Warning("[MPCompat_RunAndGunFeedback] Official RPC contract changed; no hooks installed.");
                    return;
                }
                harmony.Patch(request, prefix: new HarmonyMethod(typeof(Startup), nameof(RequestPrefix)));
                harmony.Patch(buttons, postfix: new HarmonyMethod(typeof(Startup), nameof(ButtonsPostfix)));
                // CT's native OrderEcho applies only to native relayed buttons, not its registered
                // local RunAndGun action. Read the actual component rather than its temporary delegate.
                harmony.Patch(draw, prefix: new HarmonyMethod(typeof(Startup), nameof(DrawPrefix)) { priority = Priority.Last },
                    finalizer: new HarmonyMethod(typeof(Startup), nameof(DrawFinalizer)));
                var update = AccessTools.Method(typeof(Game), "UpdatePlay", Type.EmptyTypes);
                if (update != null)
                    harmony.Patch(update, postfix: new HarmonyMethod(typeof(Startup), nameof(UpdatePostfix)));
                Log.Message("[MPCompat_RunAndGunFeedback] Official client toggle feedback hooks installed.");
            }
            catch (Exception ex)
            {
                harmony.UnpatchAll(HarmonyId);
                Log.Warning("[MPCompat_RunAndGunFeedback] Hooks were not installed: " + ex.Message);
            }
        }

        private static bool SameRequestContract(MethodInfo request, FieldInfo actionField)
        {
            if (request.DeclaringType?.FullName != "RunAndGunMultiplayer.Startup" ||
                request.DeclaringType.Assembly.GetName().Name != "RunAndGunMultiplayer" ||
                request.Name != "RequestToggle" || !request.IsStatic || request.ReturnType != typeof(void) ||
                !request.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { typeof(Pawn) }) ||
                actionField?.DeclaringType != request.DeclaringType || actionField.Name != "action" ||
                !actionField.IsStatic || actionField.FieldType != typeof(string) ||
                request.GetMethodBody()?.LocalVariables.FirstOrDefault()?.LocalType != typeof(bool))
                return false;

            return HasRequestPayload(PatchProcessor.GetOriginalInstructions(request), actionField);
        }

        private static bool HasRequestPayload(List<CodeInstruction> instructions, FieldInfo actionField)
        {
            // Reviewed CT 0.63 and 0.64 both submit [pawn, desired] to the existing action.
            // Match through the call so an unrelated array initializer cannot authorize a hook.
            OpCode[] payload =
            {
                OpCodes.Ldsfld, OpCodes.Ldc_I4_1, OpCodes.Ldc_I4_2, OpCodes.Newarr,
                OpCodes.Dup, OpCodes.Ldc_I4_0, OpCodes.Ldarg_0, OpCodes.Stelem_Ref,
                OpCodes.Dup, OpCodes.Ldc_I4_1, OpCodes.Ldloc_0, OpCodes.Box, OpCodes.Stelem_Ref
            };
            // Both reviewed builds lazily cache their completion delegate at the call site.
            OpCode[] completion =
            {
                OpCodes.Ldsfld, OpCodes.Dup, OpCodes.Brtrue_S, OpCodes.Pop,
                OpCodes.Ldsfld, OpCodes.Ldftn, OpCodes.Newobj, OpCodes.Dup, OpCodes.Stsfld,
                OpCodes.Call, OpCodes.Ret
            };
            int start = instructions.Count - payload.Length - completion.Length;
            if (start < 1 ||
                !instructions.Skip(start).Select(instruction => instruction.opcode).SequenceEqual(payload.Concat(completion)) ||
                !Equals(instructions[start].operand, actionField) ||
                !Equals(instructions[start + 3].operand, typeof(object)) ||
                !Equals(instructions[start + 11].operand, typeof(bool)) ||
                instructions[start - 1].opcode != OpCodes.Stloc_0)
                return false;

            int callback = start + payload.Length;
            var call = instructions[^2];
            if (call.operand is not MethodInfo api || !IsRequestAction(api) ||
                instructions.Count(instruction => instruction.operand is MethodInfo method && IsRequestAction(method)) != 1)
                return false;

            var delegateType = api.GetParameters()[3].ParameterType;
            return instructions[callback].operand is FieldInfo cache &&
                cache.DeclaringType?.DeclaringType == actionField.DeclaringType && cache.IsStatic &&
                cache.FieldType == delegateType && Equals(cache, instructions[callback + 8].operand) &&
                instructions[callback + 2].operand is Label cached && call.labels.Contains(cached) &&
                instructions[callback + 6].operand is ConstructorInfo constructor && constructor.DeclaringType == delegateType &&
                // The only permitted jump into the RPC expression loads the cached delegate.
                instructions.Skip(start).Sum(instruction => instruction.labels.Count) == 1 &&
                instructions.Take(start).All(instruction => !Equals(instruction.operand, cached) &&
                    (instruction.operand is not Label[] labels || !labels.Contains(cached)));
        }

        private static bool IsRequestAction(MethodInfo method)
        {
            var apiType = method.DeclaringType;
            if (method.Name != nameof(Multiplayer.RequestAction) || apiType?.FullName != typeof(Multiplayer).FullName ||
                !method.IsPublic || !method.IsStatic || method.IsGenericMethod || method.ReturnType != typeof(void))
                return false;

            if (apiType == typeof(Multiplayer))
                return method.Equals(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RequestAction)));

            // CT 0.64's own wrapper references v12; this mod still submits through its v11 bridge.
            if (apiType.Assembly.FullName != "RimworldMultiplayer.Api.v12, Version=12.0.0.0, Culture=neutral, PublicKeyToken=null")
                return false;

            var status = apiType.Assembly.GetType(typeof(ActionStatus).FullName);
            if (status?.Assembly != apiType.Assembly || !status.IsEnum || Enum.GetUnderlyingType(status) != typeof(int))
                return false;

            var completion = typeof(Action<,,>).MakeGenericType(status, typeof(object), typeof(string));
            return method.GetParameters().Select(parameter => parameter.ParameterType)
                .SequenceEqual(new[] { typeof(string), typeof(int), typeof(object[]), completion });
        }
        private static bool SyncScope()
        {
            bool client = Multiplayer.InSession && !Multiplayer.IsHost && Current.Game != null
                && Scribe.mode == LoadSaveMode.Inactive;
            int slot = client ? Multiplayer.LocalPlayer : -1;
            var peer = slot >= 0 ? Multiplayer.Player(slot) : null;
            // A local slot survives a colony or role change. Pending UI must not.
            bool active = peer is { Connected: true, IsSpectator: false };
            Ledger.Scope(Current.Game, slot, active, Environment.TickCount64, peer?.Colony ?? -1);
            return active;
        }

        private static bool TryActual(Pawn pawn, out bool actual)
        {
            actual = false;
            if (pawn == null || pawn.Destroyed || !pawn.Spawned || compType == null || enabledProperty == null)
                return false;
            ThingComp comp = pawn.AllComps.FirstOrDefault(compType.IsInstanceOfType);
            if (comp == null) return false;
            actual = (bool)enabledProperty.GetValue(comp);
            return true;
        }

        private static bool RequestPrefix(Pawn pawn)
        {
            if (!SyncScope()) return true; // host and singleplayer: official method untouched
            string action = actionIdField.GetValue(null) as string;
            if (string.IsNullOrEmpty(action) || !TryActual(pawn, out var actual))
                return true; // preserve official fallback when shape cannot be resolved
            if (!Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn)) return false;

            // Clear a settled acknowledgement before checking a quick subsequent click.
            if (Ledger.Shown(pawn.thingIDNumber, actual).HasValue) return false;
            var entry = Ledger.Begin(pawn.thingIDNumber, !actual, Environment.TickCount64);
            if (entry == null) return false;
            try
            {
                // Use the exact same public RPC/version and validated host handler as CT itself.
                Multiplayer.RequestAction(action, ExistingActionVersion, new object[] { pawn, entry.Desired },
                    (status, _, reason) =>
                    {
                        if (status == ActionStatus.Pending) return;
                        Ledger.Finish(entry, status == ActionStatus.Completed);
                        if (status != ActionStatus.Completed)
                            Log.Warning("[MPCompat_RunAndGunFeedback] Toggle not confirmed: " + reason);
                    });
            }
            catch (Exception ex)
            {
                // Never retry the original after a potentially sent request.
                Ledger.Finish(entry, false);
                Log.Warning("[MPCompat_RunAndGunFeedback] Toggle request failed: " + ex.Message);
            }
            return false;
        }

        private static void ButtonsPostfix(Pawn __1, ref IEnumerable<Gizmo> __result)
        {
            if (__result != null)
                __result = RememberOwners(__result, __1);
        }

        private static IEnumerable<Gizmo> RememberOwners(IEnumerable<Gizmo> gizmos, Pawn pawn)
        {
            foreach (var gizmo in gizmos)
            {
                // Only tag commands demonstrably rewritten by the official RunAndGun compat
                // and originating from the RunAndGun component, not unrelated toggle commands.
                if (gizmo is Command_Toggle toggle && pawn != null &&
                    toggle.toggleAction?.Method.DeclaringType?.Assembly == officialAssembly &&
                    toggle.isActive?.Method.DeclaringType?.Assembly == compType.Assembly)
                {
                    Owners.Remove(toggle);
                    Owners.Add(toggle, new Owner { Pawn = pawn });
                }
                yield return gizmo;
            }
        }

        private static void DrawPrefix(Command_Toggle __instance, out DrawState __state)
        {
            __state = null;
            if (Ledger.Count == 0 || !SyncScope() ||
                !Owners.TryGetValue(__instance, out Owner owner) ||
                !TryActual(owner.Pawn, out bool actual) ||
                !Multiplayer.CanControl(Multiplayer.LocalPlayer, owner.Pawn)) return;
            bool? shown = Ledger.Shown(owner.Pawn.thingIDNumber, actual);
            if (!shown.HasValue) return;
            __state = ApplyVisual(__instance, shown.Value);
        }

        private static DrawState ApplyVisual(Command_Toggle toggle, bool desired)
        {
            var state = new DrawState { Active = toggle.isActive, Description = toggle.defaultDesc };
            toggle.isActive = () => desired;
            toggle.defaultDesc = (state.Description ?? "") + "\nAwaiting server confirmation...";
            return state;
        }

        private static Exception DrawFinalizer(Exception __exception, Command_Toggle __instance, DrawState __state)
        {
            if (__state != null)
            {
                __instance.isActive = __state.Active;
                __instance.defaultDesc = __state.Description;
            }
            return __exception;
        }

        private static void UpdatePostfix()
        {
            if (Ledger.Count != 0) SyncScope();
        }
    }
}
