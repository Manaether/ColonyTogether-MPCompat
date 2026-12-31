using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;

static class QuantityChecks
{
    private static bool AllowInput(ref bool __result)
    {
        __result = false;
        return false;
    }

    internal static void Run(Action<bool,string> check)
    {
        var assembly = Assembly.Load("Aetherion.CaravanPlanning");
        var type = assembly.GetType("Aetherion.CaravanPlanning.QuantityInput");
        check(type != null, "quantity arrows have a caravan-specific input handler");
        var gesture = Activator.CreateInstance(type.GetNestedType("Gesture", BindingFlags.NonPublic), true);
        object Call(string method, params object[] args) => AccessTools.Method(gesture.GetType(), method).Invoke(gesture, args);
        var widget = (TransferableOneWayWidget)RuntimeHelpers.GetUninitializedObject(typeof(TransferableOneWayWidget));
        var otherWidget = (TransferableOneWayWidget)RuntimeHelpers.GetUninitializedObject(typeof(TransferableOneWayWidget));
        var steel = new TransferableOneWay();
        var wood = new TransferableOneWay();
        Call("Capture", widget, steel, 2);
        check(!(bool)Call("Matches", widget, wood, 2), "release over another row cannot adjust its quantity");
        check(!(bool)Call("Matches", widget, steel, 3), "release over another arrow cannot adjust its quantity");
        check(!(bool)Call("Matches", otherWidget, steel, 2), "release on a different tab cannot adjust its quantity");
        check((bool)Call("Matches", widget, steel, 2), "the pressed arrow still adjusts its own row");
        Call("Clear");
        check(!(bool)Call("Matches", widget, steel, 2), "a completed gesture cannot be reused");
        var draw = AccessTools.Method(type, "DrawRow");
        bool Draw(EventType evt) => (bool)draw.Invoke(null, new object[] {evt});
        check(!Draw(EventType.Layout), "layout does not rebuild visible row graphics");
        check(Draw(EventType.Repaint) && Draw(EventType.MouseDown) && Draw(EventType.MouseUp) && Draw(EventType.KeyDown),
            "repaint, pointer events and text editing still register controls in row order");
        var harmony = new Harmony("probe.caravan.quantity");
        AccessTools.Method(type, "Install").Invoke(null, new object[] {harmony});
        check(Harmony.GetPatchInfo(AccessTools.Method(typeof(TransferableUIUtility), "DoCountAdjustInterfaceInternal"))
            ?.Owners.Contains(harmony.Id) == true, "all four quantity arrows bind against the installed game method");

        var inputState = Assembly.Load("Waylith").GetType("Waylith.Input.InputState", true);
        var button = inputState.Assembly.GetType("Waylith.Input.MouseButton", true);
        var left = Enum.Parse(button, "Left");
        var record = AccessTools.Method(inputState, "OnMouseButton");
        record.Invoke(null, new[] {left, true, (object)new System.Numerics.Vector2(100, 200)});
        record.Invoke(null, new[] {left, false, (object)new System.Numerics.Vector2(100, 300)});
        var click = AccessTools.Method(type, "ClickPoint");
        var evt = new Event {type = EventType.MouseDown, button = 0, mousePosition = new Vector2(100, 400)};
        check((Vector2)click.Invoke(null, new object[] {evt}) == new Vector2(100, 200),
            "mouse-down uses the physical press rather than the later game pointer");
        evt.type = EventType.MouseUp;
        check((Vector2)click.Invoke(null, new object[] {evt}) == new Vector2(100, 300),
            "mouse-up uses its separately recorded physical position");

        var skip = AccessTools.Method(type, "UnchangedTypedCount");
        check(skip != null, "numeric repaint has a fast path for unchanged values");
        bool Skip(int previous, int typed, int max) =>
            (bool)skip.Invoke(null, new object[] {previous, typed, max});
        check(Skip(2, 2, 3) && !Skip(2, 3, 3) && !Skip(2, 2, 1),
            "unchanged in-range values avoid a rewrite while edits and clamping are still applied");

        var accelerator = assembly.GetType("Aetherion.CaravanPlanning.Accelerator");
        object Invoke(string method, params object[] args) => AccessTools.Method(accelerator, method).Invoke(null, args);
        var dialog = (Dialog_FormCaravan)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_FormCaravan));
        var saved = Event.current;
        var ui = new Harmony("probe.caravan.pointer");
        ui.Patch(AccessTools.PropertyGetter(typeof(Verse.Mouse), "IsInputBlockedNow"),
            prefix: new HarmonyMethod(typeof(QuantityChecks), nameof(AllowInput)));
        try
        {
            bool Click(bool down, TransferableOneWay item, int y)
            {
                var kind = down ? EventType.MouseDown : EventType.MouseUp;
                record.Invoke(null, new[] {left, down, (object)new System.Numerics.Vector2(100, y)});
                Event.current = new Event {type = kind, rawType = kind, button = 0, mousePosition = new Vector2(100, 400)};
                object[] scope = { dialog, null };
                object[] view = { new Rect(0, 0, 500, 500), null };
                object[] row = { widget, item, null };
                Invoke("Begin", scope);
                Invoke("StartView", view);
                Invoke("StartRow", row);
                try
                {
                    return (bool)AccessTools.Method(type,"Arrow").Invoke(null, new object[] {
                        new Rect(90, y - 10, 30, 25), "<", true, true, true, null, 0 });
                }
                finally
                {
                    Invoke("EndRow", row[2]);
                    Invoke("EndView", view[1]);
                    Invoke("End", scope[1]);
                }
            }
            check(!Click(true, steel, 200) && !Click(false, wood, 300),
                "a delayed release over wood cannot activate its arrow after pressing steel");
            check(!Click(true, steel, 200) && Click(false, steel, 200),
                "a completed steel click survives pointer movement to another row");

            var stack = (Verse.Thing)RuntimeHelpers.GetUninitializedObject(typeof(Verse.ThingWithComps));
            stack.stackCount = 12;
            steel.things.Add(stack);
            steel.ForceTo(2);
            steel.EditBuffer = "02";
            Event.current = new Event { type = EventType.KeyDown };
            object[] pass = {dialog, null};
            object[] active = {widget, steel, null};
            Invoke("Begin", pass);
            Invoke("StartRow", active);
            try
            {
                var max = steel.MaxCount;
                var apply = AccessTools.Method(type, "ApplyTypedCount");
                apply.Invoke(null, new object[] {steel, 2});
                check(steel.EditBuffer == "02", "unchanged input does not run the row setter during keyboard passes");
                apply.Invoke(null, new object[] {steel, 5});
                check(steel.CountToTransfer == 5, "a typed edit still changes the count");
                apply.Invoke(null, new object[] {steel, 99});
                check(steel.CountToTransfer == max, "a typed count is still clamped to stock");
            }
            finally
            {
                Invoke("EndRow", active[2]);
                Invoke("End", pass[1]);
            }
        }
        finally
        {
            ui.UnpatchAll(ui.Id);
            Event.current = saved;
        }
    }
}
