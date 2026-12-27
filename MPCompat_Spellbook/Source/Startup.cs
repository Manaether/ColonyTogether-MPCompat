using System;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_Spellbook
{
    // Bounded subject bridge: preserve ColonyTogether's authenticated command
    // transport, but tell it which owner the currently clicked child gizmo belongs
    // to. Never invoke arbitrary delegates on the host or mark its whole window
    // local (NativeGizmoRelay deliberately bypasses local windows).
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private static FieldInfo owner;
        [ThreadStatic] private static Thing current;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11
                || !Multiplayer.Supports(nameof(Multiplayer.RegisterGizmoSubject)))
                return;
            var entry = AccessTools.TypeByName("MRK.Spellbook.MagicBookEntry");
            var window = AccessTools.TypeByName("MRK.Spellbook.MagicBookWindow");
            if (entry == null || window == null) return;
            owner = AccessTools.Field(entry, "Owner");
            var draw = AccessTools.DeclaredMethod(window, "DrawGizmoTile", new[] { typeof(Rect), entry, typeof(float) });
            var handle = AccessTools.DeclaredMethod(window, "HandleGizmoResult", new[] { entry, typeof(GizmoResult) });
            var process = AccessTools.DeclaredMethod(window, "ProcessEntryInput", new[] { entry, typeof(Event) });
            if (owner?.FieldType != typeof(object) || draw == null || handle == null || process == null)
            {
                Log.Warning("[MPCompat_Spellbook] Expected Spellbook entry/window bindings changed; subject bridge not installed.");
                return;
            }

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), "mrk.spellbook");
            string declaration = Multiplayer.RegisterGizmoSubject(Subject);
            if (string.IsNullOrEmpty(declaration) || declaration.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            {
                Log.Warning("[MPCompat_Spellbook] ColonyTogether refused the nested gizmo subject provider.");
                return;
            }
            var harmony = new Harmony("mpcompat.spellbook");
            try
            {
                foreach (var target in new[] { draw, handle, process })
                    harmony.Patch(target,
                        prefix: new HarmonyMethod(AccessTools.Method(typeof(Startup), nameof(Begin))) { priority = Priority.First },
                        finalizer: new HarmonyMethod(AccessTools.Method(typeof(Startup), nameof(End))) { priority = Priority.Last });
                Log.Message("[MPCompat_Spellbook] Scoped nested gizmo subject bridge installed; native relay unchanged.");
                SharedBooks.Install();
            }
            catch (Exception ex)
            {
                harmony.UnpatchAll("mpcompat.spellbook");
                Log.Error("[MPCompat_Spellbook] Subject scopes rolled back: " + ex.Message);
            }
        }

        private static object Subject() => current?.Spawned == true ? current : null;

        private static void Begin(object entry, out Thing __state)
        {
            __state = current;
            // Do not infer an owner from the current UI selection; if native
            // Spellbook cannot attribute one, retain native transport selection.
            current = entry == null ? null : owner.GetValue(entry) as Thing;
        }

        private static void End(Thing __state) => current = __state;
    }
}
