using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks
{
    internal static class CompactSpellIcons
    {
        private const string PatchId = "mpcompat.manaodyssey.compactspellicons";
        private const float CardSize = 75f;
        private const float NameOverhang = 12f;

        internal static bool Install(Assembly mana)
        {
            if (AccessTools.TypeByName("UIRethemed.Gizmos.GizmoDraw") == null)
                return false;

            var renderer = mana.GetType("ManaOdyssey.Hud.SpellButton");
            var spell = mana.GetType("ManaOdyssey.SpellDef");
            if (renderer == null || spell == null)
                return false;

            var draw = AccessTools.DeclaredMethod(renderer, "Draw",
                new[] { typeof(Rect), typeof(Pawn), spell, typeof(int), typeof(Material), typeof(bool) });
            var summon = AccessTools.DeclaredMethod(renderer, "DrawSummon",
                new[] { typeof(Rect), spell, typeof(int), typeof(Material), typeof(int), typeof(int), typeof(bool), typeof(bool) });
            if (draw?.ReturnType != typeof(void) || summon?.ReturnType != typeof(void)
                || !draw.IsStatic || !summon.IsStatic)
                return false;

            var harmony = new Harmony(PatchId);
            var begin = new HarmonyMethod(typeof(CompactSpellIcons), nameof(Begin));
            var end = new HarmonyMethod(typeof(CompactSpellIcons), nameof(End));
            try
            {
                harmony.Patch(draw, prefix: begin, finalizer: end);
                harmony.Patch(summon, prefix: begin, finalizer: end);
                return true;
            }
            catch
            {
                harmony.UnpatchAll(PatchId);
                throw;
            }
        }

        // LFS passes its small tile rectangle to the vanilla command, which delegates
        // to Mana's painter. Mana lays out the artwork at 75 x 75, with a name plate
        // reaching another 12 pixels below. Fit just that artwork into the tile.
        private static void Begin(ref Rect __0, out Matrix4x4? __state)
        {
            __state = null;
            if (Event.current?.type != EventType.Repaint || !TryFit(__0, out var fit))
                return;

            var previous = GUI.matrix;
            __state = previous;
            GUI.matrix = previous * Matrix4x4.Translate(new Vector3(fit.x, fit.y, 0f))
                * Matrix4x4.Scale(new Vector3(fit.width / CardSize, fit.width / CardSize, 1f));
            __0 = new Rect(0f, 0f, CardSize, CardSize);
        }

        private static void End(Matrix4x4? __state)
        {
            if (__state.HasValue)
                GUI.matrix = __state.Value;
        }

        internal static bool TryFit(Rect tile, out Rect fit)
        {
            fit = tile;
            if (!float.IsFinite(tile.width) || !float.IsFinite(tile.height)
                || tile.width <= 0f || tile.height <= 0f || (tile.width >= CardSize && tile.height >= CardSize))
                return false;

            float scale = Math.Min(tile.width / CardSize, tile.height / (CardSize + NameOverhang));
            float width = CardSize * scale;
            float height = (CardSize + NameOverhang) * scale;
            fit = new Rect(tile.x + (tile.width - width) / 2f, tile.y + (tile.height - height) / 2f, width, height);
            return true;
        }
    }
}
