using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Waylith.Input;

namespace Aetherion.CaravanPlanning;

internal static class QuantityInput
{
    private static readonly ConditionalWeakTable<Dialog_FormCaravan, Gesture> Gestures = new();

    internal sealed class Gesture
    {
        private TransferableOneWayWidget widget;
        private TransferableOneWay row;
        private int arrow;

        internal void Capture(TransferableOneWayWidget source, TransferableOneWay item, int button)
        {
            widget = source;
            row = item;
            arrow = button;
        }

        internal bool Matches(TransferableOneWayWidget source, TransferableOneWay item, int button) =>
            ReferenceEquals(widget, source) && ReferenceEquals(row, item) && arrow == button;

        internal void Clear()
        {
            widget = null;
            row = null;
        }
    }

    internal static Gesture For(Dialog_FormCaravan dialog) => Gestures.GetOrCreateValue(dialog);

    // Waylith sends the latest pointer to GUI passes, even if the click arrived
    // earlier in the frame. Use the captured physical event position for arrows.
    internal static Vector2? ClickPoint(Event evt)
    {
        if (evt == null || evt.button != 0 || evt.type is not (EventType.MouseDown or EventType.MouseUp))
            return null;
        var expected = evt.type == EventType.MouseDown ? InputEventType.MouseDown : InputEventType.MouseUp;
        var events = InputState.EventsThisFrame;
        for (int i = events.Count - 1; i >= 0; i--)
        {
            var input = events[i];
            if (input.rawType == expected && input.mouseButton == Waylith.Input.MouseButton.Left)
                return new Vector2(input.MousePosition.X, input.MousePosition.Y);
        }
        return null;
    }

    internal static bool DrawRow(EventType type) => type != EventType.Layout;

    private static bool UnchangedTypedCount(int previous, int typed, int max) =>
        typed == previous && typed >= 0 && typed <= max;

    private static void ApplyTypedCount(Transferable item, int count)
    {
        if (item.GetType() == typeof(TransferableOneWay) &&
            Accelerator.ActiveRowMaximum(item) is int max &&
            UnchangedTypedCount(item.CountToTransfer, count, max)) return;
        item.AdjustTo(count);
    }

    private static bool Arrow(Rect rect, string label, bool drawBackground,
        bool doMouseoverSound, bool active, TextAnchor? anchor, int arrow)
    {
        var evt = Event.current;
        var (gesture, widget, item, screen) = Accelerator.QuantityContext;
        if (gesture == null || item == null || evt == null || evt.button != 0 ||
            evt.type == EventType.Repaint)
            return Widgets.ButtonText(rect, label, drawBackground, doMouseoverSound, active, anchor);

        var type = screen.HasValue ? evt.rawType : evt.type;
        if (!active || !GUI.enabled || type is not (EventType.MouseDown or EventType.MouseUp)) return false;
        if (screen.HasValue && !Accelerator.RecordedClickVisible(screen.Value)) return false;
        var point = screen.HasValue ? GUIUtility.ScreenToGUIPoint(screen.Value) : evt.mousePosition;
        if (!rect.Contains(point) || Mouse.IsInputBlockedNow) return false;
        if (type == EventType.MouseDown)
        {
            gesture.Capture(widget, item, arrow);
            evt.Use();
            return false;
        }
        if (!gesture.Matches(widget, item, arrow)) return false;
        gesture.Clear();
        evt.Use();
        return true;
    }

    private static IEnumerable<CodeInstruction> BindArrows(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var button = AccessTools.DeclaredMethod(typeof(Widgets), "ButtonText", new[] {
            typeof(Rect), typeof(string), typeof(bool), typeof(bool), typeof(bool), typeof(TextAnchor?) });
        if (code.Count(i => i.Calls(button)) != 4)
            throw new InvalidOperationException("Unexpected caravan quantity button layout");
        var adjust = AccessTools.DeclaredMethod(typeof(Transferable), nameof(Transferable.AdjustTo));
        var numeric = AccessTools.DeclaredMethod(typeof(Widgets), "TextFieldNumeric", generics: new[] {typeof(int)});
        var numericCall = code.FindIndex(i => i.Calls(numeric));
        int apply = numericCall < 0 ? -1 : code.FindIndex(numericCall + 1, i => i.Calls(adjust));
        if (apply < 0 || apply - numericCall > 5)
            throw new InvalidOperationException("Unexpected caravan numeric field layout");
        code[apply].opcode = OpCodes.Call;
        code[apply].operand = AccessTools.DeclaredMethod(typeof(QuantityInput), nameof(ApplyTypedCount));
        int arrow = 0;
        foreach (var instruction in code)
        {
            if (instruction.Calls(button))
            {
                var index = new CodeInstruction(OpCodes.Ldc_I4, arrow++);
                index.MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return index;
                instruction.operand = AccessTools.DeclaredMethod(typeof(QuantityInput), nameof(Arrow));
            }
            yield return instruction;
        }
    }

    internal static void Install(Harmony h) => h.Patch(
        AccessTools.DeclaredMethod(typeof(TransferableUIUtility), "DoCountAdjustInterfaceInternal"),
        transpiler: new HarmonyMethod(typeof(QuantityInput), nameof(BindArrows)));
}
