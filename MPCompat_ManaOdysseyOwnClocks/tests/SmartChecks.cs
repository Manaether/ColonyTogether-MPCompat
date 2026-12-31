using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

internal static partial class NativeCastChecks
{
    private static int ownerId = 2;
    private static bool observer;
    private static int chips;
    private static float chipY;
    private static bool CountChip(float __1, ref bool __result)
    {
        chips++;
        chipY = __1;
        __result = true;
        return false;
    }
    private static bool Roster(ref MpPlayer __result)
    {
        __result = (MpPlayer)Activator.CreateInstance(typeof(MpPlayer), BindingFlags.Instance | BindingFlags.NonPublic |
            BindingFlags.Public, null, new object[] { 1, "Guest", 0, false, observer, true, 2 }, null);
        return false;
    }
    private static bool ModeOwner(ref int __result) { __result = ownerId; return false; }
    private static bool NoScope(ref IDisposable __result) { __result = null; return false; }

    private static void SmartChecks(Assembly mana, string workshop, Pawn caster, ThingComp comp, Def spell,
        Command mage, Func<Command, GizmoState> tile, Action<bool, string> check)
    {
        var smart = Assembly.LoadFrom(Path.Combine(workshop, "3856532344/1.7/Assemblies/MOSmartAutocast.dll"))
            .GetType("MOSmartAutocast.ManaPeaceCast", true);
        var fixture = new Harmony("isolated.smart.fixture");
        var peace = AccessTools.DeclaredMethod(smart, "PeaceOf").CreateDelegate<Func<object, bool, IList>>();
        bool Peace() => peace(comp, false)?.Contains(spell) == true;
        bool Auto() => (bool)AccessTools.Method(comp.GetType(), "IsAuto").Invoke(comp, new object[] { spell });
        void Set(object o, string key, object value) => AccessTools.Field(o.GetType(), key).SetValue(o, value);
        var f = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
        void Stub(string name, string method) => fixture.Patch(AccessTools.Method(typeof(Multiplayer), name),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), method));
        Stub("Player", nameof(Roster));
        Stub("ThingColony", nameof(ModeOwner));
        Stub("ColonyScope", nameof(NoScope));
        f.def = new FactionDef { isPlayer = true };
        f.loadID = 2;
        caster.thingIDNumber = 980;
        caster.def.race.intelligence = Intelligence.Humanlike;
        Set(caster, "factionInt", f);
        var core = (ThingComp)Activator.CreateInstance(mana.GetType("ManaOdyssey.Core.CompManaCore", true));
        core.parent = caster;
        caster.AllComps.Add(core);
        void Click(bool shift, int x = 145, int y = 100, bool ctrl = false)
        {
            Event.current = new Event { type = EventType.MouseDown, button = 1, mousePosition = new Vector2(x, y),
                shift = shift, modifiers = (shift ? EventModifiers.Shift : 0) | (ctrl ? EventModifiers.Control : 0) };
            rendered = 0;
        }
        // Avoid drawing game windows in the headless console.
        fixture.Patch(AccessTools.DeclaredMethod(typeof(Command), nameof(Command.GizmoOnGUI)),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(FinishTile)));
        fixture.Patch(AccessTools.DeclaredMethod(smart, "DrawChip"),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(CountChip)));
        fixture.Patch(AccessTools.DeclaredMethod(mage.GetType(), "DrawIcon"),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(Skip)));
        RuntimeHelpers.RunClassConstructor(smart.Assembly.GetType("MOSmartAutocast.Main", true).TypeHandle);
        host = false;
        int baseline = sends;
        Click(true); tile(mage);
        check(Peace() && !Auto() && sends == baseline, "unbridged SmartAutoCast changes PEACE only on the guest");
        peace(comp, true).Clear();
        check(SmartModes.Install(mana), "install SmartAutoCast controls and host guards");
        check(AccessTools.DeclaredMethod(smart, "PeaceCapable").Invoke(null, new object[] { spell }) is true,
            "SmartAutoCast recognizes Healing Sap's PEACE rule");
        var supported = AccessTools.DeclaredMethod(AccessTools.TypeByName("ColonyTogether.ModActionValues"), "Supported");
        bool CanSend(Type type, bool result) => (bool)supported.Invoke(null, new object[] { type, result, 0 });
        var registered = AccessTools.DeclaredMethod(typeof(SmartModes), nameof(SmartModes.SpellModes));
        check(registered.GetParameters().All(a => CanSend(a.ParameterType, false)) && CanSend(registered.ReturnType, true),
            "the installed ColonyTogether action codec supports the request and response types");
        var database = typeof(DefDatabase<>).MakeGenericType(spell.GetType());
        AccessTools.Method(database, "Add", new[] { spell.GetType() }).Invoke(null, new object[] { spell });
        host = false;
        var compact = new GizmoRenderParms { shrunk = true };
        var area = new Rect(130, 85, 30, 30);
        int start = sends;
        Event.current = new Event { type = EventType.Repaint };
        mage.DrawIcon(area, null, compact);
        mage.DrawIcon(area, null, compact);
        check(sends == start + 1 && payload is [Pawn, Map, "", 0], "visible guest tiles fetch one snapshot per mage");
        var lateFetch = reply;
        int previous = sends;
        Click(true, 161);
        tile(mage);
        check(rendered == 1 && sends == previous && !Peace(), "Shift+right click cannot bleed into a neighboring tile");
        Click(true, ctrl: true);
        tile(mage);
        check(rendered == 1 && sends == previous && !Peace(), "Ctrl+Shift+right click remains available for LFS");
        Click(true); obscured = true; tile(mage); obscured = false;
        check(rendered == 1 && sends == previous && !Peace(), "covered Smart tiles leave both modes unchanged");
        Click(true);
        var result = tile(mage);
        check(result == GizmoState.Clear && Event.current.type == EventType.Used && sends == previous + 1 &&
            !Peace() && !Auto(), "guest Shift+right-click must request PEACE without mutating either mode locally");
        check(requestId == "SpellModes:1" && requestVersion == 1 &&
            payload is [Pawn sent, Map sentMap, "MO_Spell_Wood_HealingSap", 4] && sent == caster && sentMap == map,
            "Smart request carries caster, exact map, spell and desired mode");
        string Handle() => SmartModes.SpellModes((Pawn)payload[0], (Map)payload[1], (string)payload[2], (int)payload[3]);
        check(Handle() == "", "guests cannot apply their own requests");
        var firstReply = reply;
        firstReply(ActionStatus.Pending, null, "");
        Click(true); tile(mage);
        check(sends == previous + 1 && !Peace(), "a pending click cannot be applied twice");
        host = true;
        ownerId = 3;
        check(Handle() == "" && !Peace(), "other colony cannot configure this mage despite a control grant");
        ownerId = 0;
        check(Handle() == "", "unknown ownership in separate colonies refuses changes");
        ownerId = 2;
        observer = true; check(Handle() == "", "a spectator cannot change spell preferences"); observer = false;
        control = false; check(Handle() == "", "control revocation before host receipt wins"); control = true;
        learned = false; check(Handle() == "", "an unlearned spell without an artefact is refused"); learned = true;
        check(SmartModes.SpellModes(caster, MakeMap(), spell.defName, 4) == "", "a stale map cannot authorize a toggle");
        check(SmartModes.SpellModes(caster, map, "Missing", 4) == "" &&
            SmartModes.SpellModes(caster, map, spell.defName, 9) == "", "unknown spell and invalid mode are rejected");
        string RoundTrip(string input)
        {
            var encoder = AccessTools.DeclaredMethod(supported.DeclaringType, "Encode");
            var decoder = AccessTools.DeclaredMethod(supported.DeclaringType, "Decode");
            var encoded = encoder.Invoke(null, new object[] { input, typeof(string), 0 });
            return (string)decoder.Invoke(null, new object[] { encoded, typeof(string), 0 });
        }
        var state = RoundTrip(Handle());
        check(state.Length > 0 && Peace() && !Auto() && state == Handle() && peace(comp, false).Count == 1,
            "the host enables PEACE once even if the request repeats");
        host = false;
        peace(comp, false).Clear();
        firstReply(ActionStatus.Completed, state, "");
        lateFetch(ActionStatus.Completed, "\n", "");
        check(Peace() && !Auto(), "a late refresh cannot overwrite the confirmed PEACE change");
        var matrix = GUI.matrix;
        chips = 0;
        Event.current = new Event { type = EventType.Repaint };
        mage.DrawIcon(area, null, compact);
        check(chips == 1 && chipY == 2.5f && GUI.matrix.Equals(matrix), "compact PEACE badge uses its own row and restores the GUI transform");
        // LFS FixedIconPatches.Begin replaces a shrunk rect with a scaled 75px canvas.
        chips = 0;
        mage.DrawIcon(new Rect(area.x, area.y, 75f, 75f), null, compact);
        check(chips == 1 && GUI.matrix.Equals(matrix), "PEACE remains visible on the LFS 75px canvas");
        int autoSends = sends;
        Click(false); tile(mage);
        check(sends == autoSends + 1 && Event.current.type == EventType.Used, "cluster AUTO consumes one click and submits once");
        check(!Auto() && Peace() && (int)payload[3] == 2, "plain compact right-click requests AUTO and preserves PEACE");
        host = true;
        state = Handle();
        check(Auto() && Peace() && state == Handle(), "host AUTO is independent and repeat-safe");
        host = false;
        AccessTools.Method(comp.GetType(), "ToggleAuto").Invoke(comp, new object[] { spell });
        reply(ActionStatus.Completed, state, "");
        check(Auto() && Peace(), "guest displays both modes after host confirmation");
        chips = 0;
        Event.current = new Event { type = EventType.Repaint };
        mage.DrawIcon(area, null, compact);
        check(chips == 1 && chipY == 15.5f && GUI.matrix.Equals(matrix), "compact PEACE badge moves below AUTO without spilling into the next tile");
        Click(true);
        var full = mage.GizmoOnGUI(new Vector2(130f, 85f), 75f, default);
        check(full.State == GizmoState.Clear && (int)payload[3] == 3 && Peace(), "full-size Shift+right-click requests PEACE off");
        host = true;
        state = Handle();
        check(!Peace() && Auto(), "last PEACE entry can be removed without disabling AUTO");
        host = false;
        peace(comp, true).Add(spell);
        reply(ActionStatus.Completed, state, "");
        firstReply(ActionStatus.Completed, "\n" + spell.defName, "");
        check(!Peace() && Auto(), "explicit empty PEACE state survives a delayed earlier response");
        Click(false);
        mage.GizmoOnGUI(new Vector2(130f, 85f), 75f, default);
        check((int)payload[3] == 1 && Auto(), "full-size plain click requests AUTO off");
        host = true;
        state = Handle();
        check(state == "\n" && RoundTrip(state) == state && !Auto() && !Peace(),
            "the real CT codec preserves a response with both lists explicitly empty");
        check(SmartModes.SpellModes(caster, map, "", 0) == state, "refresh after the last removal returns explicit empty lists");
        var second = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        second.thingIDNumber = 981;
        second.def = caster.def;
        Set(second, "factionInt", f);
        var otherComp = (ThingComp)Activator.CreateInstance(comp.GetType());
        otherComp.parent = second;
        var secondCore = (ThingComp)Activator.CreateInstance(core.GetType());
        secondCore.parent = second;
        Set(second, "comps", new List<ThingComp> { secondCore, otherComp });
        check(SmartModes.SpellModes(second, map, spell.defName, 4) == "\n" + spell.defName &&
            !Peace() && !Auto(), "two mages with the same spell keep independent settings");
        host = false;
        reply(ActionStatus.Completed, state, "");
        check(!Auto() && !Peace() && sends == previous + 4, "four toggles produced four guest requests");
        host = true;
        Click(true); tile(mage);
        check(Peace() && !Auto() && sends == previous + 4, "host right-click applies locally through the same eligibility checks");
        Click(true); tile(mage);
        check(!Peace(), "host can switch PEACE off");
        inSession = false;
        Click(true); tile(mage);
        check(Peace() && !Auto() && sends == previous + 4, "single-player uses SmartAutoCast's original Shift handler");
        peace(comp, true).Clear();
        inSession = true;
        fixture.UnpatchAll(fixture.Id);
        SmartAuthorityChecks(mana, smart, caster, spell, check);
        AccessTools.Method(database, "Remove", new[] { spell.GetType() }).Invoke(null, new object[] { spell });
    }
}
