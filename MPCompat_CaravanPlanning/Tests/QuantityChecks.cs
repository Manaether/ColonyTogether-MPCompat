using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;

static class QuantityChecks
{
    private static EventType pointerEvent;
    private static Vector3 pointer;
    private static bool MousePosition(ref Vector3 __result)
    {
        __result = pointer;
        return false;
    }

    private static bool Button(MethodBase __originalMethod, int __0, ref bool __result)
    {
        __result = __0 == 0 && (__originalMethod.Name switch
        {
            "GetMouseButtonDown" => pointerEvent == EventType.MouseDown,
            "GetMouseButtonUp" => pointerEvent == EventType.MouseUp,
            _ => pointerEvent != EventType.MouseUp
        });
        return false;
    }

    private static int foodReads;
    private static bool FakeFilter()
    {
        foodReads++;
        return false;
    }

    private static bool AllowInput(ref bool __result)
    {
        __result = false;
        return false;
    }

    internal static void Run(Action<bool,string> check, bool dragFirst, bool dragLast)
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
        var drag = new Harmony("probe.dragselect");
        void InstallDrag()
        {
            string path = Path.Combine(Environment.GetEnvironmentVariable("RW_WS"), "2599942235/1.7/Assemblies/DragSelect.dll");
            var patch = Assembly.LoadFrom(path).GetType("DragSelect.HarmonyPatch_TransferableUIUtility", true);
            drag.CreateClassProcessor(patch).Patch();
        }
        if (dragFirst) InstallDrag();
        AccessTools.Method(type, "Install").Invoke(null, new object[] {harmony});
        if (dragLast) InstallDrag();
        var target = AccessTools.Method(typeof(TransferableUIUtility), "DoCountAdjustInterfaceInternal");
        if (dragFirst || dragLast)
            check(Harmony.GetPatchInfo(target).InnerPostfixes.Any(p => p.owner == drag.Id),
                "DragSelect retains its actual inner hook alongside quantity handling");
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
            ui.Patch(AccessTools.PropertyGetter(typeof(Dialog_ManageFoodPolicies), "FoodGlobalFilter"),
                prefix: new HarmonyMethod(typeof(QuantityChecks), nameof(FakeFilter)));
            var warm = AccessTools.Method(accelerator, "PrepareFoodFilter");
            check(warm != null, "global food options can be prepared outside click events");
            void Warm(EventType kind) => warm.Invoke(null, new object[] {kind});
            Warm(EventType.MouseUp);
            Warm(EventType.KeyDown);
            check(foodReads == 0, "input never triggers early food option initialization");
            Warm(EventType.Repaint);
            Warm(EventType.Repaint);
            check(foodReads == 1, "the native filter is requested once at repaint");
            bool Arrow(EventType kind, TransferableOneWay item, int y, bool result, MethodInfo nativeDrag = null)
            {
                if (kind is EventType.MouseDown or EventType.MouseUp)
                    record.Invoke(null, new[] {left, (object)(kind == EventType.MouseDown), new System.Numerics.Vector2(100, y)});
                Event.current = new Event {type = kind, rawType = kind, button = 0, mousePosition = new Vector2(100, 400)};
                object[] scope = { dialog, null };
                object[] view = { new Rect(0, 0, 500, 500), null };
                object[] row = { widget, item, null };
                Invoke("Begin", scope);
                Invoke("StartView", view);
                Invoke("StartRow", row);
                try
                {
                    if (nativeDrag != null)
                    {
                        pointerEvent = kind;
                        pointer = new Vector3(100, y, 0);
                        Event.current.mousePosition = new Vector2(100, y);
                        object[] args = {new Rect(90, y - 10, 30, 25), item, false};
                        nativeDrag.Invoke(null, args);
                        result = (bool)args[2];
                    }
                    return (bool)AccessTools.Method(type,"Arrow").Invoke(null, new object[] {
                        result, new Rect(90, y - 10, 30, 25), 0 });
                }
                finally
                {
                    Invoke("EndRow", row[2]);
                    Invoke("EndView", view[1]);
                    Invoke("End", scope[1]);
                }
            }
            bool Click(bool down, TransferableOneWay item, int y) =>
                Arrow(down ? EventType.MouseDown : EventType.MouseUp, item, y, !down);
            check(!Click(true, steel, 200) && !Click(false, wood, 300),
                "a delayed release over wood cannot activate its arrow after pressing steel");
            check(!Click(true, steel, 200) && Click(false, steel, 200),
                "a completed steel click survives pointer movement to another row");
            check(!Click(true, steel, 200) && Arrow(EventType.MouseDrag, wood, 300, true) &&
                !Arrow(EventType.MouseDrag, wood, 300, false) && !Click(false, steel, 200),
                "held drags honor DragSelect decisions without adding a release click");
            check(!Arrow(EventType.Repaint, wood, 300, true),
                "repaint cannot duplicate a release after a completed gesture");

            var filter = AccessTools.Method(type, "NeedsInput");
            check(filter != null, "quantity inputs skip unrelated rows");
            bool Needs(EventType evt, bool hit = false, bool focused = false) =>
                (bool)filter.Invoke(null, new object[] {evt, hit, focused});
            check(Enumerable.Range(0,28).Count(i => Needs(EventType.MouseDown, i == 10)) == 1 &&
                Enumerable.Range(0,28).Count(i => Needs(EventType.MouseUp, i == 10)) == 1,
                "a click only needs one of 28 cargo rows per input event");
            check(Enumerable.Range(0,28).Count(i => Needs(EventType.KeyDown, false, i == 6)) == 1,
                "keyboard input follows the focused field");
            check(!Needs(EventType.Used) && !Needs(EventType.MouseDown) && !Needs(EventType.ScrollWheel) &&
                Needs(EventType.Repaint) && Needs(EventType.MouseDrag, true) && Needs(EventType.MouseDrag, false, true),
                "tab clicks and scrolling bypass cargo controls, repaint and drag stay live");

            var stack = (Verse.Thing)RuntimeHelpers.GetUninitializedObject(typeof(Verse.ThingWithComps));
            stack.stackCount = 12;
            steel.things.Add(stack);
            stack.thingIDNumber = 100;
            var other = (Verse.Thing)RuntimeHelpers.GetUninitializedObject(typeof(Verse.ThingWithComps));
            other.thingIDNumber = 101;
            other.stackCount = 8;
            wood.things.Add(other);
            if (dragFirst || dragLast)
            {
                foreach (var name in new[] {"GetMouseButtonDown","GetMouseButtonUp","GetMouseButton"})
                    ui.Patch(AccessTools.Method(typeof(Input),name,new[] {typeof(int)}),
                        prefix: new HarmonyMethod(typeof(QuantityChecks),nameof(Button)));
                ui.Patch(AccessTools.PropertyGetter(typeof(Input),"mousePosition"),
                    prefix: new HarmonyMethod(typeof(QuantityChecks),nameof(MousePosition)));
                var hook = Harmony.GetPatchInfo(target).InnerPostfixes.Single(p => p.owner == drag.Id).PatchMethod;
                check(!Arrow(EventType.MouseDown, steel, 200, false, hook) &&
                    Arrow(EventType.MouseDrag, wood, 300, false, hook) &&
                    !Arrow(EventType.MouseDrag, wood, 300, false, hook) &&
                    Arrow(EventType.MouseDrag, steel, 200, false, hook) &&
                    !Arrow(EventType.MouseUp, steel, 200, false, hook),
                    "installed DragSelect detects distinct rows, suppresses repeats and releases without another click");
            }
            var cargo = Enumerable.Range(0, 28).Select(i => i == 6 ? steel :
                new TransferableOneWay { things = {stack} }).ToArray();
            var owner = AccessTools.Method(type,"For").Invoke(null, new object[] {dialog});
            var focus = AccessTools.Method(owner.GetType(),"Focus");
            var route = AccessTools.Method(type, "RouteInput");
            bool restored = true, sawPress = false;
            int Routed(EventType kind, int key = 0)
            {
                var previousKey = GUIUtility.keyboardControl;
                GUIUtility.keyboardControl = key;
                Event.current = new Event {type = kind, rawType = kind, mousePosition = new Vector2(100, 400)};
                object[] scope = {dialog, null};
                object[] view = {new Rect(0, 0, 500, 900), null};
                Invoke("Begin", scope);
                Invoke("StartView", view);
                int routed = 0;
                try
                {
                    for (int i = 0; i < cargo.Length; i++)
                    {
                        object[] row = {widget,cargo[i],null};
                        Invoke("StartRow",row);
                        try
                        {
                            object[] args = {new Rect(0, kind == EventType.Used ? 0 : i*30, 240, 30),
                                cargo[i], 0, 12, false, null};
                            if ((bool)route.Invoke(null, args))
                            {
                                routed++;
                                if (kind == EventType.MouseDown)
                                    sawPress = Event.current.mousePosition == new Vector2(100, 200);
                            }
                            AccessTools.Method(type,"RestorePointer").Invoke(null, new[] {args[5]});
                            restored &= Event.current.mousePosition == new Vector2(100, 400);
                        }
                        finally { Invoke("EndRow",row[2]); }
                    }
                    return routed;
                }
                finally
                {
                    Invoke("EndView",view[1]);
                    Invoke("End",scope[1]);
                    GUIUtility.keyboardControl = previousKey;
                }
            }
            focus.Invoke(owner, new object[] {widget,steel,505,7});
            check(Routed(EventType.KeyDown,505) == 1 && Routed(EventType.KeyDown,606) == 28,
                "typed input reaches only its editor and unknown focus falls back safely");
            check(Routed(EventType.Used) == 0 && Routed(EventType.ScrollWheel) == 0 &&
                Routed(EventType.Repaint) == 28, "consumed tab and scroll events bypass 28 cargo controls, repaint draws all");
            record.Invoke(null, new[] {left, true, (object)new System.Numerics.Vector2(100, 200)});
            check(Routed(EventType.MouseDown) == 1 && sawPress && restored,
                "native buttons see the recorded press and the next control gets the current position back");
            record.Invoke(null, new[] {left, false, (object)new System.Numerics.Vector2(100, 950)});
            check(Routed(EventType.MouseUp) == 0, "pointer outside the viewport never activates a cargo control");
            var field = (Rect)AccessTools.Method(type,"Field").Invoke(null, new object[] {new Rect(0,0,240,30)});
            string fieldName = "TextField" + field.y.ToString("F0") + field.x.ToString("F0");
            var occurrences = (Dictionary<string,int>)AccessTools.Field(typeof(GUI), "_nameOccurrences").GetValue(null);
            int prior = occurrences.GetValueOrDefault(fieldName);
            var nextId = AccessTools.Property(typeof(GUIUtility), "NextControlId");
            int beforeId = (int)nextId.GetValue(null);
            check(Routed(EventType.Used) == 0 && occurrences.GetValueOrDefault(fieldName) == prior + 28 &&
                (int)nextId.GetValue(null) == beforeId + 28,
                "skipped rows reserve their native text field names and keyboard control IDs");
            (cargo[6],cargo[7]) = (cargo[7],cargo[6]);
            check(Routed(EventType.KeyDown,505) == 0,
                "scrolling a different item under the focused field never transfers the typed amount to it");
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
