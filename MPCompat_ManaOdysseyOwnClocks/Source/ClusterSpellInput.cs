using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks
{
    internal static class ClusterSpellInput
    {
        private static Type mage, summon, shadowKeep;
        private static FieldInfo preview, entry;
        private static Func<bool> editing;

        internal static bool Install(Assembly mana)
        {
            var draw = AccessTools.TypeByName("UIRethemed.Gizmos.GizmoDraw");
            if (draw == null)
                return false;

            var tile = AccessTools.DeclaredMethod(draw, "ThemedShrunk", new[] {
                typeof(Command), typeof(Vector2), typeof(float), typeof(GizmoRenderParms), typeof(List<Gizmo>) });
            var edit = draw.Assembly.GetType("UIRethemed.Gizmos.EditMode")?.GetProperty("On")?.GetMethod;
            mage = mana.GetType("ManaOdyssey.Command_Spell");
            summon = mana.GetType("ManaOdyssey.Command_SummonSpell");
            shadowKeep = mana.GetType("ManaOdyssey.Command_ShadowKeep");
            preview = mage?.GetField("looksOnly");
            entry = summon?.GetField("entry");
            if (tile?.ReturnType != typeof(GizmoResult) || !tile.IsStatic ||
                edit?.ReturnType != typeof(bool) || !edit.IsStatic ||
                preview?.FieldType != typeof(Action) || entry == null || entry.FieldType != mana.GetType("ManaOdyssey.SummonSpell"))
                return false;

            editing = edit.CreateDelegate<Func<bool>>();
            new Harmony("mpcompat.manaodyssey.clusterinput").Patch(tile,
                prefix: new HarmonyMethod(typeof(ClusterSpellInput), nameof(RightClick)));
            return true;
        }

        // LFS has already offered the click to its arrangement menu. Its compact
        // draw path skips Mana's GizmoOnGUI overrides, including CT's summon hooks.
        private static bool RightClick(Command __0, Vector2 __1, float __2, GizmoRenderParms __3,
            ref GizmoResult __result)
        {
            var e = Event.current;
            if (e?.type != EventType.MouseDown || e.button != 1 || e.control || __0 == null)
                return true;

            var command = __0;
            var type = command.GetType();
            if (type != mage && type != summon && type != shadowKeep)
                return true;

            // Mana checks a full-size command rectangle. Limit it to the real tile
            // first so it cannot take clicks from adjacent spells or the folder.
            if (!Mouse.IsOver(new Rect(__1.x, __1.y, __2, __2)) || editing())
                return true;

            // Shadow Keep has its own right-click action even with looksOnly set.
            if ((type == mage && preview.GetValue(command) != null) ||
                (type == summon && entry.GetValue(command) == null))
                return true;

            __result = command.GizmoOnGUI(__1, __2, __3);
            return e.type != EventType.Used;
        }
    }
}
