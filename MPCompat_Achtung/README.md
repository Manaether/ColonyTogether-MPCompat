# [AE-MPCompat] - Achtung!

Compatibility add-on for [Achtung!](https://steamcommunity.com/sharedfiles/filedetails/?id=730936602). Package ID: `mpcompat.achtung`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `brrainz.achtung`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- **1.0.1** reconciles the current host pawn’s cached forced jobs with the authoritative ForcedWork dictionary before ContinueJob. After an in-place load, the cache may still hold work that RemoveForcedJob cannot find. The old loop could repeatedly retrieve the same exhausted job. A replacement queue is reused, and a removed queue stays removed. This does not change order authorization, target eligibility, saved fields or network messages.

- Relays forced-work lightning-bolt orders, including radius drags, using a host action that carries the original map. The host checks control and eligibility for each pawn, scopes the order to the owner's colony, and expands/constrains targets on the host rather than trusting a client preview.
- ColonyTogether 0.64 can route the lightning-bolt order through Achtung's shared ForceWork branch when generic mode, native client input and the action declaration are active. Its payload carries pawns, work giver, cell and radius, and the receiver uses each pawn's current map. MPCompat handles the guest click before that branch and sends a single host action with the original map. The host can reject a pawn that moved to another map while carrying the same cell coordinates. The host and single-player menu paths continue through Achtung, and ColonyTogether's long-press timing correction can still run on the drag tracker.
- Restores draft state when forced work fails; relays opposite-draft menu actions after the draft confirmation, Alt-drag drafting, and Escape cancellation. Normal movement still uses ColonyTogether's ordered jobs.
- Publishes `ForcedWork` changes immediately with `SendNow`, refreshes the client `Pawn_AchtungThinker` replica and preserves started/cancelled state on save and reload.
- Relays Clean Room, Fight Fire and portal entry through `NativeOrders` with native eligibility rechecks; preserves the vanilla/Achtung single-player branches without globally enabling Zetrith multiplayer or introducing a duplicate tick.

## Verification and limitations

Run `dotnet run --project tests/Probe.csproj -c Release -- --achtung` with the [repository test environment](../README.md#run-the-checks) and game and Harmony build properties. The isolated test uses the installed Achtung DLL, a simulated controllable pawn and an empty map. It reloads an empty joblist through Verse Scribe, then calls the native continuation. A guard stops repeated removals at the fourth attempt. The 1.0.0 DLL trips that guard. The 1.0.1 DLL passes 29 checks, including zero removals after a cleared queue, a replacement queue with a pending job, and preservation of client and single-player behavior.

For live validation on a disposable world, have a guest force a radius of plant cutting, cancel or replace the work as targets disappear and issue a firefighting order. Verify that the host keeps ticking, only current tasks resume, both colonies retain control and reconnecting does not resurrect cancelled jobs. A rejected stale firefighting menu can still be legitimate. A stalled host tick alone does not identify the stalled method.

Partial coverage. Host settings are authoritative, while client previews and menu availability may differ. The shared regression suite (`tests/Achtung.cs` and action-contract checks) checks installed target bindings, multiplayer branch selection, draft/force payloads, exactly one Clean Room/Fire/portal request, host replay, and portal validation. The force drag probe checks a single guest request with the original map and radius after a map change. With 0.64 it applies ColonyTogether's actual transpiler and simulates its shared mode check. Live multiplayer validation is pending. Test a host, guest, and observer using a copied save: force and cancel orders, radius drag, draft transitions, cleaning/fire/portal actions, rejection on unauthorized pawns, and a reload or late join with forced work still active.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
