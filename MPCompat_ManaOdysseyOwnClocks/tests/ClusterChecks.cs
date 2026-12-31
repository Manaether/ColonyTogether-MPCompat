using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using UnityEngine;
using Verse;
using Verse.Sound;

internal static partial class NativeCastChecks
{
    // At the last possible rendering boundary, do not draw frames or play audio in the
    // console. The actual compact dispatch, Mana input methods and CT handlers run.
    private static int rendered, keepOpened;
    private static bool obscured;
    private static bool Blocked(ref bool __result) { __result = obscured; return false; }
    private static bool OpenKeep() { keepOpened++; return false; }
    private static bool FinishTile(ref GizmoResult __result)
    {
        rendered++;
        __result = new GizmoResult(GizmoState.Mouseover);
        return false;
    }

    private static void ClusterClicks(Assembly mana, Pawn sprout, object summoned, object entry,
        Def spell, MethodInfo setAuto, Action<bool, string> check)
    {
        string workshop = Environment.GetEnvironmentVariable("RW_WS");
        check(!ClusterSpellInput.Install(mana), "without LFS no compact input patch is installed");
        Assembly.LoadFrom(Path.Combine(workshop, "3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
        var lfs = Assembly.LoadFrom(Path.Combine(workshop, "3864299640/Versions/1.7/Assemblies/UIRethemedGizmos.dll"));
        var draw = lfs.GetType("UIRethemed.Gizmos.GizmoDraw", true);
        var render = AccessTools.DeclaredMethod(draw, "ThemedShrunk");
        var tile = AccessTools.DeclaredMethod(draw, "OnGUIShrunk", render.GetParameters().Select(p => p.ParameterType).ToArray());
        var fixture = new Harmony("isolated.manaodyssey.clusters");
        // Run LFS's real ThemedShrunk dispatch. Stub only the vanilla renderer.
        fixture.Patch(AccessTools.DeclaredMethod(typeof(Command), nameof(Command.GizmoOnGUIShrunk)),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(FinishTile)) { priority = Priority.Last });
        fixture.Patch(AccessTools.Method(typeof(SoundStarter), nameof(SoundStarter.PlayOneShotOnCamera)),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(Skip)));
        fixture.Patch(AccessTools.PropertyGetter(typeof(Mouse), nameof(Mouse.IsInputBlockedNow)),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(Blocked)));
        fixture.Patch(AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.Hud.Window_ShadowKeep", true), "Open"),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(OpenKeep)));
        var edit = AccessTools.Field(lfs.GetType("UIRethemed.Gizmos.EditMode", true), "on");
        object New(string name) => RuntimeHelpers.GetUninitializedObject(mana.GetType("ManaOdyssey." + name, true));
        void Set(object o, string key, object value) => AccessTools.Field(o.GetType(), key).SetValue(o, value);
        bool SummonAuto() => (bool)AccessTools.Field(entry.GetType(), "auto").GetValue(entry);
        var caster = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        caster.def = new ThingDef { race = new RaceProperties() };
        var comp = (ThingComp)Activator.CreateInstance(mana.GetType("ManaOdyssey.CompManaCast", true));
        comp.parent = caster;
        Set(caster, "comps", new List<ThingComp> { comp });
        bool MageAuto() => (bool)AccessTools.Method(comp.GetType(), "IsAuto").Invoke(comp, new object[] { spell });
        var mage = (Command)New("Command_Spell");
        Set(mage, "pawn", caster);
        Set(mage, "spell", spell);
        var summon = (Command)New("Command_SummonSpell");
        Set(summon, "summon", summoned);
        Set(summon, "entry", entry);
        Set(summon, "spell", spell);

        var previous = Event.current;
        var oldHost = host;
        var oldEdit = edit.GetValue(null);
        var oldAuto = SummonAuto();
        int previousSends = sends;
        var topLeft = new Vector2(130f, 85f);
        GizmoState Draw(Command command) =>
            ((GizmoResult)tile.Invoke(null, new object[] { command, topLeft, 30f, new GizmoRenderParms(),
                new List<Gizmo> { command } })).State;
        void EventAt(float x = 145, float y = 100, int button = 1, bool ctrl = false, EventType type = EventType.MouseDown)
        {
            Event.current = new Event
            {
                type = type, button = button, mousePosition = new Vector2(x, y),
                modifiers = ctrl ? EventModifiers.Control : EventModifiers.None
            };
            rendered = 0;
        }
        try
        {
            host = true;
            check(!MageAuto(), "the test mage starts in manual mode");
            EventAt();
            Draw(mage);
            check(rendered == 1 && !MageAuto() && sends == previousSends,
                "LFS alone reaches the shrunk renderer without invoking Mana mage AUTO");
            host = false;
            EventAt();
            Draw(summon);
            check(rendered == 1 && SummonAuto() == oldAuto && sends == previousSends,
                "LFS alone does not submit the native summon SetAuto order");
            host = true;
            check(ClusterSpellInput.Install(mana), "LFS compact input bridge installed");
            check(typeof(ClusterSpellInput).Assembly.GetType("MPCompat_ManaOdysseyOwnClocks.CompactSpellIcons") == null,
                "LFS owns cluster artwork without an additional Mana drawing patch");
            EventAt();
            var state = Draw(mage);
            check(MageAuto() && state == GizmoState.Clear && Event.current.type == EventType.Used && rendered == 0,
                "cluster right-click uses Mana's normal mage input and consumes the event");
            Draw(mage);
            check(MageAuto() && rendered == 1, "an already consumed event cannot toggle a second time");
            EventAt(159, 114);
            Set(mage, "disabled", true);
            Draw(mage);
            check(!MageAuto() && rendered == 0, "a disabled casting button can still return to manual mode");
            Set(mage, "disabled", false);
            void PassThrough(string name)
            {
                var before = Event.current.type;
                Draw(mage);
                check(rendered == 1 && !MageAuto() && Event.current.type == before, name);
            }
            EventAt(160, 90); PassThrough("right edge belongs to the gap or next tile");
            EventAt(140, 116); PassThrough("tile below is outside the actual hit box");
            EventAt(button: 0); PassThrough("left click remains a cast");
            EventAt(ctrl: true); PassThrough("Ctrl+right click remains available for arranging folders");
            obscured = true;
            EventAt(); PassThrough("an overlapping window blocks the click");
            obscured = false;
            edit.SetValue(null, true);
            EventAt(); PassThrough("LFS editing keeps control of the tile");
            edit.SetValue(null, false);
            EventAt(type: EventType.MouseUp); PassThrough("mouse release cannot trigger another toggle");
            EventAt(type: EventType.Repaint); PassThrough("repainting leaves the setting unchanged");
            Set(mage, "looksOnly", (Action)(() => throw new Exception("preview cast")));
            EventAt(); PassThrough("preview-only buttons do not become toggles");
            var keep = (Command)New("Command_ShadowKeep");
            Set(keep, "looksOnly", (Action)(() => throw new Exception("keep cast")));
            EventAt();
            check(Draw(keep) == GizmoState.Clear && keepOpened == 1 && Event.current.type == EventType.Used,
                "Shadow Keep keeps its special right-click action");
            EventAt(); Draw((Command)New("Command_SummonSpell"));
            check(rendered == 1 && Event.current.type == EventType.MouseDown, "a missing summon entry is left alone");
            EventAt(); Draw(new Command_Action());
            check(rendered == 1 && Event.current.type == EventType.MouseDown, "other compact commands keep their own click");
            check(sends == previousSends, "no cast orders were created by compact input");
            host = false;
            Set(entry, "auto", true);
            EventAt();
            check(Draw(summon) == GizmoState.Clear && Event.current.type == EventType.Used && SummonAuto()
                && sends == previousSends + 1 && requestId == "SetAuto:1" && requestVersion == 1 &&
                payload is [Pawn sent, "MO_Spell_Wood_HealingSap", false] && sent == sprout,
                "a guest compact summon toggle sends one native SetAuto request without speculative state");
            host = true;
            check(setAuto.Invoke(null, payload) is true && !SummonAuto(), "host applies the requested manual mode");
            host = false;
            EventAt();
            check(Draw(summon) == GizmoState.Clear && !SummonAuto() && sends == previousSends + 2
                && requestId == "SetAuto:1" && payload is [Pawn again, "MO_Spell_Wood_HealingSap", true] && again == sprout,
                "a second guest click requests auto mode exactly once");
            host = true;
            check(setAuto.Invoke(null, payload) is true && SummonAuto(), "host restores automatic mode");
            if (Environment.GetCommandLineArgs().Contains("--smart"))
            {
                Set(mage, "looksOnly", null);
                SmartChecks(mana, workshop, caster, comp, spell, mage, Draw, check);
            }
        }
        finally
        {
            host = oldHost;
            edit.SetValue(null, oldEdit);
            Set(entry, "auto", oldAuto);
            obscured = false;
            Event.current = previous;
            fixture.UnpatchAll(fixture.Id);
        }
    }
}
