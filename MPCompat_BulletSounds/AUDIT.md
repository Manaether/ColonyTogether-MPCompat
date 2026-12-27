# Bullet Sounds 1.7 / ColonyTogether audio replay audit

Observed installed mod `senilia.bulletsounds` (Workshop 3806470380), game 1.7.5041, ColonyTogether Workshop 3825809806 / API v11.

## Findings

- Vanilla burst audio invokes `soundCast.PlayOneShot` at the source cell and `soundCastTail.PlayOneShotOnCamera(caster.Map)`. Bullet Sounds fills thread-static `GunTailContext` for the originating verb, including shooter position/map and selected weapon context.
- `SoundStarter_PlayOneShot_VacuumNoTail.Prefix` depends on that context, local listener position and zoom, and may skip its original sound while playing a recursively modified one with `InNestedTailPlay=true`. Fallback tail recursion can happen without the nested marker.
- CT `GenericCameraSoundRecord.Prefix` records camera event def + map but not shooter cell/weapon context; its native replay invokes `PlayOneShotOnCamera` without the host's verb scope. Bullet Sounds consequently refuses context-dependent tails on guest. `GenericSoundRecord.Postfix` records positional original calls and also nested attenuated calls when `GenericEffects.Recording`, even if the original method was suppressed. That combination can lead to missing, repeated or host-attenuated sound on guests.
- `GenericEffects.Sound` carries source cell, map, volume/pitch factors and all `SoundInfo.DefinedParameters` (`param:` prefix); native replay recreates the parameters via `SetParameter` before `PlayOneShot`.

## Experimental mitigation

Keep CT's existing native effect queue and map routing. Replace only a non-player-specific, recognized raw camera tail when Bullet Sounds' source map matches the event map and its cell is in bounds. Encode source context into native positional metadata (version marker, technology and rapid-fire booleans, optional ThingDef short hash). Client sees the marker, checks current map, reconstructs thread-static context for its own mix, and converts back to camera sound; restores context in finalizer even after exceptions. No new RPC, gameplay state, timers, or commands. Identical modlist and definitions on each seat required. Avoid sending host listener-attenuated duplicate nested sounds while retaining original raw record; fallback nested tails and explicit nested attenuation are guarded. Other camera/UI sounds retain CT's original path; single-player is unchanged.

## Verification

Build net10.0 Release: zero warnings/errors. Standalone probe covers installed native & Bullet Sounds member signatures, real Harmony hook binding, source filtering, native packet field roundtrip, passthrough of ordinary sounds, one positional event per host tail, nested/outer restoration, guest context reconstruction/restoration, map exclusion and SP passthrough. No in-game MP test yet. Native CT private member bindings are checked on startup; a future update may require adapting the module.

## Live test (host + guest, disposable save)

1. Both players use matching mod list and Bullet Sounds fix, ideally same in-game audio settings first. Play from each seat, compare nearby and distant visual camera views.
2. Test same source on same map while host camera is distant/zoomed out and guest near, then reverse; compare individual listener with equivalent single-player view. Check no doubled sounds and that unrelated UI or impacts still play normally.
3. Test guest on different colony/map, map switches and reconnect. No audio from unrelated map, no exceptions, no repeated old sounds.
4. Check mod-defined high-tech, custom tail overrides, disabled tails, rapid playback, vanilla impact and ground hit sounds. CE/vehicle-specific variants not covered independently: retain experimental label until demonstrated.
