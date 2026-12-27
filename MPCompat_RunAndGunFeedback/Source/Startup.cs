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
            // Reviewed native IL pushes the existing action ID, protocol v1 and two arguments.
            var instructions = PatchProcessor.GetOriginalInstructions(request);
            var api = AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RequestAction));
            if (api == null || instructions.Count(i => i.Calls(api)) != 1) return false;
            for (int i = 0; i + 3 < instructions.Count; i++)
            {
                if (instructions[i].opcode == OpCodes.Ldsfld && Equals(instructions[i].operand, actionField) &&
                    instructions[i + 1].opcode == OpCodes.Ldc_I4_1 &&
                    instructions[i + 2].opcode == OpCodes.Ldc_I4_2 &&
                    instructions[i + 3].opcode == OpCodes.Newarr && Equals(instructions[i + 3].operand, typeof(object)))
                    return true;
            }
            return false;
        }

        private static bool SyncScope()
        {
            bool client = Multiplayer.InSession && !Multiplayer.IsHost && Current.Game != null
                && Scribe.mode == LoadSaveMode.Inactive;
            Ledger.Scope(Current.Game, client ? Multiplayer.LocalPlayer : -1, client, Environment.TickCount64);
            return client;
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
