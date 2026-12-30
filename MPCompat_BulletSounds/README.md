# [AE-MPCompat] - Bullet Sounds

Compatibility add-on for [Bullet Sounds](https://steamcommunity.com/sharedfiles/filedetails/?id=3806470380). Package ID: `mpcompat.bulletsounds`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `Ludeon.RimWorld`, `brrainz.harmony`, `Rimworld.Multiplayer`, `senilia.bulletsounds`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Preserves Bullet Sounds' source map and position for recognized raw camera-tail audio events through ColonyTogether's existing positional effect metadata. The encoded marker also carries the relevant sound context; no new gameplay RPC or shared timers are added.
- Reconstructs and restores the thread-local context for the guest's own listener mix instead of replaying the host's attenuation. Filters by current map and suppresses duplicate nested host records while preserving the original raw event.
- Leaves ordinary positional sounds, unrelated UI/camera sounds, and single-player playback on their existing paths. Private ColonyTogether and Bullet Sounds bindings are checked before the hooks are used.

## Verification and limitations

Follow the [shared build steps](../README.md#run-the-checks) to set `RW_GAME`, `RW_WS` and `RW_REPO`. From the repository root, run `dotnet run --project MPCompat_BulletSounds/tests/Probe.csproj -c Release`.

Experimental. The module-specific isolated probe (`tests/Probe.csproj`) covers native signatures, Harmony hook binding, packet-field roundtrip, map/source validation, ordinary-sound passthrough, nested context restoration, duplicate suppression, and guest reconstruction. It does not play an actual multiplayer audio session. See [AUDIT.md](AUDIT.md) for the full findings, design, and test matrix. Test matched host/guest cameras near and far, same and different maps, map switching/reconnect, custom tails, and disabled tails. CE and vehicle-specific sound paths have not been independently validated.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
