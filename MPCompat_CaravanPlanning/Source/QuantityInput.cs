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
        private TransferableOneWay editor;
        private TransferableOneWayWidget editorWidget;
        private int editorId, editorNumber;
        internal bool Dragged { get; set; }
        internal bool HasPress(TransferableOneWayWidget source) => row != null && widget == source;

        internal void Focus(TransferableOneWayWidget source, TransferableOneWay item, int id, int number)
        {
            editorWidget = source;
            editor = item;
            editorId = id;
            editorNumber = number;
        }

        internal void CheckFocus(TransferableOneWayWidget source, TransferableOneWay item, int number)
        {
            if (editorId == 0 || GUIUtility.keyboardControl != editorId) return;
            // Waylith can reuse the same named control for different cargo after
            // scrolling, filtering or switching tabs. Never type into its successor.
            if ((number == editorNumber) == (editorWidget == source && editor == item)) return;
            if (GUIUtility.hotControl == editorId) GUIUtility.hotControl = 0;
            GUIUtility.keyboardControl = 0;
            editorId = 0;
            editor = null;
            editorWidget = null;
        }

        // Unknown focus (e.g. another mod moved it) keeps the native keyboard path.
        internal bool Editing(TransferableOneWayWidget source, TransferableOneWay item, int id) =>
            id != 0 && (editorId != id || (editorWidget == source && editor == item));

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
            Dragged = false;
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

    private static bool NeedsInput(EventType type, bool hit, bool focused) => type switch
    {
        EventType.MouseDown => hit,
        EventType.MouseUp or EventType.MouseDrag => hit || focused,
        EventType.KeyDown or EventType.KeyUp => focused,
        EventType.Used or EventType.ScrollWheel or EventType.MouseMove => false,
        _ => true
    };

    // Waylith numbers identically named text fields by occurrence. Reserve both
    // IDs in the original order even when this pass needs no text editing.
    private static readonly Func<int?> consumeName = AccessTools.DeclaredMethod(typeof(GUI),
        "ConsumeNextControlName", Type.EmptyTypes)?.CreateDelegate<Func<int?>>();

    private static Rect Field(Rect bounds)
    {
        var center = bounds.Rounded().center;
        Rect numeric = new Rect(center.x - 45f, center.y - 12.5f, 90f, 25f).Rounded().ContractedBy(2f);
        numeric.xMax -= 15f;
        numeric.xMin += 16f;
        return numeric;
    }

    private static void ReserveField(Rect field)
    {
        GUI.SetNextControlName("TextField" + field.y.ToString("F0") + field.x.ToString("F0"));
        GUIUtility.GetControlID(FocusType.Keyboard, field);
        consumeName();
    }

    private static bool RouteInput(Rect __0, Transferable __1, int __3, int __4, bool __7,
        out Vector2? __state)
    {
        __state = null;
        var (gesture, widget, item, screen) = Accelerator.QuantityContext;
        if (gesture == null || item == null || !ReferenceEquals(__1, item) ||
            item.GetType() != typeof(TransferableOneWay) || item.AnyThing is null or Pawn ||
            __7 || !item.Interactive || consumeName == null || __3 != 0) return true;
        gesture.CheckFocus(widget, item, Accelerator.NextField());
        if (item.CountToTransfer < 0 || item.CountToTransfer > __4) return true;
        var evt = Event.current;
        if (evt == null || evt.type == EventType.Repaint) return true;
        var kind = evt.type;
        bool hit = false;
        if (kind is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag)
        {
            hit = screen.HasValue
                ? Accelerator.RecordedClickVisible(screen.Value) && __0.Contains(GUIUtility.ScreenToGUIPoint(screen.Value))
                : __0.Contains(evt.mousePosition);
        }
        bool focused = kind is EventType.KeyDown or EventType.KeyUp
            ? gesture.Editing(widget, item, GUIUtility.keyboardControl)
            : GUIUtility.hotControl == GUIUtility.keyboardControl &&
                gesture.Editing(widget, item, GUIUtility.hotControl);
        if (NeedsInput(kind, hit, focused))
        {
            // Native ButtonText can consume the event before its result hook.
            // Give the whole control the physical click while it processes it.
            if (screen.HasValue && kind is EventType.MouseDown or EventType.MouseUp)
            {
                __state = evt.mousePosition;
                evt.mousePosition = GUIUtility.ScreenToGUIPoint(screen.Value);
            }
            return true;
        }
        ReserveField(Field(__0));
        Accelerator.CountSkipped();
        return false;
    }

    private static void RememberEditor(Rect __0, Transferable __1, bool __runOriginal)
    {
        if (!__runOriginal || Accelerator.InputEvent != EventType.MouseDown ||
            GUIUtility.hotControl == 0 || GUIUtility.hotControl != GUIUtility.keyboardControl) return;
        var (gesture, widget, item, _) = Accelerator.QuantityContext;
        if (gesture != null && item != null && ReferenceEquals(__1, item) &&
            Field(__0).Contains(Event.current.mousePosition))
            gesture.Focus(widget, item, GUIUtility.keyboardControl, Accelerator.FieldNumber);
    }

    private static void RestorePointer(Vector2? __state)
    {
        if (__state.HasValue) Event.current.mousePosition = __state.Value;
    }

    // Leave the actual ButtonText calls in place. DragSelect's Harmony inner
    // postfix needs those targets and supplies the result during held drags.
    private static bool Arrow(bool original, Rect rect, int arrow)
    {
        var evt = Event.current;
        var (gesture, widget, item, screen) = Accelerator.QuantityContext;
        if (gesture == null || item == null || evt == null || evt.button != 0) return original;
        var type = Accelerator.InputEvent;
        if (type is not (EventType.MouseDown or EventType.MouseUp))
        {
            if (original && type is EventType.MouseDrag or EventType.Repaint)
            {
                if (!gesture.HasPress(widget)) return false;
                gesture.Dragged = true;
            }
            return original;
        }
        if (!GUI.enabled || gesture.Dragged) return false;
        if (screen.HasValue && !Accelerator.RecordedClickVisible(screen.Value)) return false;
        var point = screen.HasValue ? GUIUtility.ScreenToGUIPoint(screen.Value) : evt.mousePosition;
        if (!rect.Contains(point) || Mouse.IsInputBlockedNow) return false;
        if (type == EventType.MouseDown)
        {
            gesture.Capture(widget, item, arrow);
            if (evt.type != EventType.Used) evt.Use();
            return false;
        }
        if (!gesture.Matches(widget, item, arrow)) return false;
        gesture.Clear();
        if (evt.type != EventType.Used) evt.Use();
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
        for (int i = 0; i < code.Count; i++)
        {
            yield return code[i];
            if (!code[i].Calls(button)) continue;
            // RimWorld 1.7 passes a local Rect, label, three true flags and a null anchor.
            if (i < 8 || !code[i-8].IsLdloc() || !code[i-4].LoadsConstant(1) ||
                code[i-2].opcode != OpCodes.Initobj)
                throw new InvalidOperationException("Unexpected quantity button arguments");
            yield return code[i-8].Clone();
            yield return new CodeInstruction(OpCodes.Ldc_I4, arrow++);
            yield return CodeInstruction.Call(typeof(QuantityInput), nameof(Arrow));
        }
    }

    internal static void Install(Harmony h)
    {
        h.Patch(AccessTools.DeclaredMethod(typeof(TransferableUIUtility), "DoCountAdjustInterfaceInternal"),
            transpiler: new HarmonyMethod(typeof(QuantityInput), nameof(BindArrows)));
        h.Patch(AccessTools.DeclaredMethod(typeof(TransferableUIUtility), "DoCountAdjustInterface"),
            prefix: new HarmonyMethod(typeof(QuantityInput), nameof(RouteInput)),
            postfix: new HarmonyMethod(typeof(QuantityInput), nameof(RememberEditor)),
            finalizer: new HarmonyMethod(typeof(QuantityInput), nameof(RestorePointer)));
    }
}
