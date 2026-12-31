using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks;

// Both clicks happen in GizmoOnGUI, before CT's ProcessInput relay. PEACE is
// stored in SmartAutoCast's weak table, outside CT's component change hash.
internal static class SmartModes
{
    private const string Owner = "mpcompat.manaodyssey.smartautocast";
    private const string WorkshopOwner = "claude.mo.smartautocast";
    private const int Version = 1;
    private const int Read = 0, AutoOff = 1, AutoOn = 2, PeaceOff = 3, PeaceOn = 4;
    private static Type command, component;
    private static FieldInfo pawnField, spellField, preview, autoSet;
    private static MethodInfo resolve, isAuto, toggle, canAuto;
    private static Func<Pawn, Def, bool> knows;
    private static Func<object, bool, IList> peace;
    private static Func<object, bool> peaceCapable;
    private static Action<object, object[]> chip;
    private static Action<bool> tick;
    private static string action;

    internal static bool Install(Assembly mana)
    {
        var smart = AccessTools.TypeByName("MOSmartAutocast.ManaPeaceCast");
        if (smart == null) return false;
        var official = AccessTools.TypeByName("ManaOdysseyMultiplayer.SpellOrders");
        if (smart.Assembly.ManifestModule.ModuleVersionId != new Guid("ac1b0784-7fee-4083-bf50-a6ed193875d9") ||
            mana.ManifestModule.ModuleVersionId != ReviewedBuilds.Mana ||
            official == null || ReviewedBuilds.Core() is not Assembly core ||
            !ReviewedBuilds.Matches(core.ManifestModule.ModuleVersionId, official.Assembly.ManifestModule.ModuleVersionId))
            throw new InvalidOperationException("Unverified SmartAutoCast, Mana Odyssey or ColonyTogether build.");

        // StaticConstructorOnStartup order can vary with the two optional mods.
        RuntimeHelpers.RunClassConstructor(smart.Assembly.GetType("MOSmartAutocast.Main", true).TypeHandle);
        var spell = mana.GetType("ManaOdyssey.SpellDef", true);
        command = mana.GetType("ManaOdyssey.Command_Spell", true);
        component = mana.GetType("ManaOdyssey.CompManaCast", true);
        var gui = AccessTools.DeclaredMethod(command, "GizmoOnGUI");
        if (Harmony.GetPatchInfo(gui)?.Prefixes.Any(p => p.owner == WorkshopOwner && p.PatchMethod.Name == "BeforeIcon") != true)
            throw new InvalidOperationException("SmartAutoCast did not install its spell controls.");
        pawnField = command.GetField("pawn");
        spellField = command.GetField("spell");
        preview = command.GetField("looksOnly");
        autoSet = component.GetField("autoCast");
        isAuto = component.GetMethod("IsAuto");
        toggle = component.GetMethod("ToggleAuto");
        canAuto = mana.GetType("ManaOdyssey.ManaCastAI", true).GetMethod("CanAutoCast");
        resolve = AccessTools.Method(typeof(DefDatabase<>).MakeGenericType(spell), "GetNamedSilentFail", new[] { typeof(string) });
        var checkSpell = AccessTools.DeclaredMethod(official, "Knows");
        if (AccessTools.DeclaredField(official, "Native").GetValue(null) == null &&
            Harmony.GetPatchInfo(checkSpell)?.Transpilers.Any(p => p.PatchMethod.DeclaringType == typeof(NativeSpells)) != true)
            throw new InvalidOperationException("The native spell ownership check is unavailable.");
        knows = checkSpell.CreateDelegate<Func<Pawn, Def, bool>>();
        peace = AccessTools.DeclaredMethod(smart, "PeaceOf").CreateDelegate<Func<object, bool, IList>>();
        peaceCapable = AccessTools.DeclaredMethod(smart, "PeaceCapable").CreateDelegate<Func<object, bool>>();
        chip = AccessTools.DeclaredMethod(smart, "AfterIcon").CreateDelegate<Action<object, object[]>>();
        tick = AccessTools.DeclaredMethod(smart, "PlayTick").CreateDelegate<Action<bool>>();
        if (pawnField == null || spellField == null || preview == null || autoSet == null ||
            isAuto == null || toggle == null || canAuto == null || resolve == null)
            throw new MissingMemberException("Missing Mana spell mode binding.");

        var harmony = new Harmony(Owner);
        try
        {
            SmartAuthority.Install(harmony, mana, smart);
            harmony.Patch(gui, prefix: new HarmonyMethod(typeof(SmartModes), nameof(Click))
                { priority = Priority.First + 1, before = new[] { WorkshopOwner } });
            harmony.Patch(AccessTools.DeclaredMethod(command, "DrawIcon"),
                postfix: new HarmonyMethod(typeof(SmartModes), nameof(Icon)));
            action = Multiplayer.RegisterAction(typeof(SmartModes), nameof(SpellModes), Version, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(action) || action.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("CT refused the SmartAutoCast mode action.");
            return true;
        }
        catch
        {
            harmony.UnpatchAll(Owner);
            throw;
        }
    }

    private static ThingComp Comp(Pawn pawn) => pawn?.AllComps?.FirstOrDefault(c => c.GetType() == component);
    private static Def Spell(string name) => resolve.Invoke(null, new object[] { name }) as Def;

    // CT resolves the authenticated requester. An allied Care grant never gives
    // permission to configure the other player's mage.
    internal static string SpellModes(Pawn pawn, Map map, string name, int mode)
    {
        if (!Multiplayer.InSession || !Multiplayer.IsHost || pawn == null || pawn.Dead || !pawn.Spawned ||
            pawn.Map != map || map == null || pawn.Faction?.def?.isPlayer != true ||
            mode < Read || mode > PeaceOn || name == null || name.Length > 256 || (mode == Read) != (name.Length == 0))
            return "";
        int slot = Multiplayer.CurrentPlayer;
        var peer = Multiplayer.Player(slot);
        if (peer == null || !peer.Connected || peer.IsSpectator || peer.Colony < 0 ||
            !Multiplayer.CanControl(slot, pawn)) return "";
        int colony = Multiplayer.ThingColony(pawn);
        if (peer.Colony == 0 ? colony != -1 : colony != peer.Colony) return "";
        var comp = Comp(pawn);
        if (comp == null) return "";
        using (Multiplayer.ColonyScope(pawn.Faction))
        {
            if (mode != Read)
            {
                var spell = Spell(name);
                if (spell == null || spell.defName != name || !knows(pawn, spell)) return "";
                // An explicit desired state is safe to retry even when another
                // controller has already set the same mode. Always reply with both lists.
                if (mode == PeaceOn || mode == PeaceOff)
                {
                    if (mode == PeaceOn && !peaceCapable(spell)) return "";
                    var list = peace(comp, mode == PeaceOn);
                    if (mode == PeaceOn && !list.Contains(spell)) list.Add(spell);
                    if (mode == PeaceOff) list?.Remove(spell);
                }
                else
                {
                    var args = new object[] { spell };
                    if (mode == AutoOn && !(bool)canAuto.Invoke(null, args)) return "";
                    if ((bool)isAuto.Invoke(comp, args) != (mode == AutoOn)) toggle.Invoke(comp, args);
                }
            }
            // Include explicit empty lists. Removing the last PEACE spell must also replicate.
            return Snapshot(comp);
        }
    }

    private static string Snapshot(ThingComp comp)
    {
        static string Names(IEnumerable defs) => defs == null ? "" : string.Join(",", defs.OfType<Def>().Select(d => d.defName));
        return Names((IEnumerable)autoSet.GetValue(comp)) + "\n" + Names(peace(comp, false));
    }

    private static bool Click(Command __instance, Vector2 __0, float __1, ref GizmoResult __result)
    {
        var e = Event.current;
        if (e?.type != EventType.MouseDown || e.button != 1 || __instance.GetType() != command ||
            preview.GetValue(__instance) != null || !Multiplayer.InSession ||
            !Mouse.IsOver(new Rect(__0.x, __0.y, __instance.GetWidth(__1), 75f))) return true;

        // The compact LFS path already clipped this hit to the real tile.
        bool shift = e.shift || (e.modifiers & EventModifiers.Shift) != 0;
        e.Use();
        __result = new GizmoResult(GizmoState.Clear);
        var pawn = pawnField.GetValue(__instance) as Pawn;
        var spell = spellField.GetValue(__instance) as Def;
        var comp = Comp(pawn);
        if (comp == null || spell == null || !pawn.Spawned) return false;
        bool active = shift ? peace(comp, false)?.Contains(spell) == true
            : (bool)isAuto.Invoke(comp, new object[] { spell });
        int mode = shift ? (active ? PeaceOff : PeaceOn) : (active ? AutoOff : AutoOn);
        Send(pawn, comp, spell.defName, mode);
        return false;
    }

    private sealed class View
    {
        internal long nextRead, pendingUntil;
        internal string pendingSpell;
        internal int pendingMode;
        internal int revision;
    }
    private static readonly ConditionalWeakTable<Pawn, View> views = new();

    // Refresh visible guest mages, once per pawn instead of once per spell.
    // Reconnects, newly learned heal defaults and changes from a co-owner can
    // otherwise leave the weak table stale until the next complete pawn save.
    private static void Send(Pawn pawn, ThingComp comp, string name, int mode)
    {
        var map = pawn.Map;
        var game = Current.Game;
        var view = views.GetOrCreateValue(pawn);
        long now = Environment.TickCount64;
        if (now < view.pendingUntil && (mode == Read || (view.pendingSpell == name && view.pendingMode == mode))) return;
        view.nextRead = now + 8000;
        if (mode == Read && (!Multiplayer.InSession || Multiplayer.IsHost || !pawn.Spawned || comp == null)) return;
        if (Multiplayer.IsHost)
        {
            if (mode != Read) Feedback(SpellModes(pawn, map, name, mode).Length != 0, mode);
            return;
        }
        var faction = pawn.Faction;
        int revision = ++view.revision;
        if (mode != Read)
        {
            view.pendingSpell = name;
            view.pendingMode = mode;
            view.pendingUntil = now + 5000;
        }
        try
        {
            Multiplayer.RequestAction(action, Version, new object[] { pawn, map, name, mode }, Complete);
        }
        catch (Exception ex)
        {
            Log.WarningOnce("[MPCompat_ManaOdysseyOwnClocks] SmartAutoCast request failed: " +
                ex.GetBaseException().Message, 0x4D4F5301);
            Complete(ActionStatus.Rejected, null, "");
        }

        void Complete(ActionStatus status, object data, string reason)
        {
            if (status == ActionStatus.Pending || view.revision != revision) return;
            ++view.revision;
            view.pendingUntil = 0;
            if (game != Current.Game || !Multiplayer.InSession || Multiplayer.IsHost || !pawn.Spawned ||
                pawn.Map != map || pawn.Faction != faction || Comp(pawn) != comp) return;
            bool accepted = status == ActionStatus.Completed && data is string state && Apply(comp, state);
            if (!accepted && mode != Read) view.nextRead = 0;
            if (mode != Read) Feedback(accepted, mode);
        }
    }

    // Only the host response updates the guest's display. Resolve every name
    // before replacing either list so a missing definition can't erase local state.
    private static bool Apply(ThingComp comp, string state)
    {
        if (string.IsNullOrEmpty(state) || state.Length > 16384) return false;
        if (Snapshot(comp) == state) return true;
        var parts = state.Split('\n');
        if (parts.Length != 2) return false;
        var values = parts.Select(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Spell).ToArray()).ToArray();
        if (values.Any(group => group.Any(d => d == null))) return false;
        var set = autoSet.GetValue(comp);
        var add = set.GetType().GetMethod("Add");
        set.GetType().GetMethod("Clear").Invoke(set, null);
        foreach (var def in values[0]) add.Invoke(set, new object[] { def });
        var list = peace(comp, true);
        list.Clear();
        foreach (var def in values[1]) list.Add(def);
        return true;
    }

    private static void Feedback(bool accepted, int mode)
    {
        if (accepted) tick(mode == AutoOn || mode == PeaceOn);
        else Messages.Message("Autocast change refused. Check spell eligibility and colony control.", MessageTypeDefOf.RejectInput, false);
    }

    private static void Icon(Command __instance, Rect __0, GizmoRenderParms __2)
    {
        if (Event.current?.type != EventType.Repaint || __instance.GetType() != command ||
            preview.GetValue(__instance) != null || pawnField.GetValue(__instance) is not Pawn pawn) return;
        var view = views.GetOrCreateValue(pawn);
        if (Environment.TickCount64 >= view.nextRead) Send(pawn, Comp(pawn), "", Read);
        if (!__2.shrunk || !float.IsFinite(__0.width) || !float.IsFinite(__0.height) ||
            __0.width <= 0f || __0.height <= 0f || Comp(pawn) is not ThingComp comp ||
            peace(comp, false)?.Contains(spellField.GetValue(__instance)) != true) return;
        // LFS FixedIconPatches supplies a 75px canvas until its finalizer runs.
        // Fit only SmartAutoCast's PEACE badge if the caller supplied a smaller tile.
        float scale = Math.Min(1f, Math.Min(__0.width, __0.height) / 75f);
        var saved = GUI.matrix;
        try
        {
            GUI.matrix = saved * Matrix4x4.Translate(new Vector3(__0.x, __0.y, 0f))
                * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            chip(__instance, new object[] { Vector2.zero, 75f, __2 });
        }
        finally { GUI.matrix = saved; }
    }
}
