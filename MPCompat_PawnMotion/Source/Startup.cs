using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_PawnMotion;

[StaticConstructorOnStartup]
public static class Startup
{
    private const string Id = "mpcompat.pawnmotion";
    private static readonly Guid ColonyTogether063 = new("d7ff6516-be96-42a1-aa41-2d23a7f4eb62");
    private static readonly Guid ColonyTogether064 = new("756c567e-e714-4b13-820a-276642c1c53f");
    private static readonly ConditionalWeakTable<JitterHandler, Sample> Seen = new();
    private static AccessTools.FieldRef<Pawn_DrawTracker, JitterHandler> jitter;
    private static Func<Map, int> mapTick;

    private sealed class Sample
    {
        public int MapId;
        public int First;
        public int Duration;
    }

    static Startup()
    {
        if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11) return;
        var effects = AccessTools.TypeByName("ColonyTogether.GenericEffects");
        var build = effects?.Module.ModuleVersionId;
        if (build != ColonyTogether063 && build != ColonyTogether064)
        {
            Log.Warning("[MPCompat_PawnMotion] Unverified ColonyTogether build. Motion changes disabled.");
            return;
        }

        var harmony = new Harmony(Id);
        try
        {
            Type Ct(string name) => effects.Assembly.GetType("ColonyTogether." + name, true);
            var dedicated = AccessTools.PropertyGetter(Ct("DedicatedServer"), "On").CreateDelegate<Func<bool>>();
            if (!dedicated()) return;

            mapTick = AccessTools.DeclaredMethod(Ct("ColonyClocks"), "MapTick", new[] { typeof(Map) })
                .CreateDelegate<Func<Map, int>>();
            jitter = AccessTools.FieldRefAccess<Pawn_DrawTracker, JitterHandler>("jitterer");
            var shake = AccessTools.DeclaredMethod(effects, "Shake", new[] { typeof(Pawn) });
            if (shake?.ReturnType != typeof(Vector3)) throw new MissingMethodException("GenericEffects.Shake(Pawn)");
            var hit = AccessTools.DeclaredMethod(typeof(JitterHandler), "AddOffset", new[] { typeof(float), typeof(float) });
            harmony.Patch(hit, postfix: new HarmonyMethod(typeof(Startup), nameof(NewImpulse)));
            harmony.Patch(shake, postfix: new HarmonyMethod(typeof(Startup), nameof(Capture)));
            Log.Message("[MPCompat_PawnMotion] Dedicated server recoil expiration enabled.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(Id);
            Log.Error("[MPCompat_PawnMotion] Could not install recoil expiration. " + ex);
        }
    }

    // A real hit, even one at the same angle and magnitude, starts a new lifetime.
    private static void NewImpulse(JitterHandler __instance) => Seen.Remove(__instance);

    // CT reads this value when it builds a motion update. On a headless server the
    // normal camera-limited PostTickVisuals pass can leave an old jolt in the drawer.
    // Expire only the transmitted copy, never the underlying pawn or animation.
    private static void Capture(Pawn __0, ref Vector3 __result)
    {
        if (__result == Vector3.zero || __0?.Map is not Map map) return;
        var handler = jitter(__0.Drawer);
        if (handler == null) return;
        int now = mapTick(map);
        var sample = Seen.GetOrCreateValue(handler);
        if (sample.Duration == 0 || sample.MapId != map.uniqueID || now < sample.First)
        {
            sample.MapId = map.uniqueID;
            sample.First = now;
            // RimWorld 1.7 JitterHandler fades 0.018 tiles per tick, capped at 0.35 tiles.
            sample.Duration = Math.Clamp((int)MathF.Ceiling(__result.magnitude / 0.018f), 1, 20);
        }
        if (now - sample.First >= sample.Duration) __result = Vector3.zero;
    }
}
