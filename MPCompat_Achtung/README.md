# [MPCompat] Achtung!

Compatibility add-on for [Achtung!](https://steamcommunity.com/sharedfiles/filedetails/?id=730936602). Package ID: `mpcompat.achtung`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `brrainz.achtung`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Relays forced-work lightning-bolt orders, including radius drags, using a host action that carries the original map. The host checks control and eligibility for each pawn, scopes the order to the owner's colony, and expands/constrains targets on the host rather than trusting a client preview.
- Restores draft state when forced work fails; relays opposite-draft menu actions after the draft confirmation, Alt-drag drafting, and Escape cancellation. Normal movement still uses ColonyTogether's ordered jobs.
- Publishes `ForcedWork` changes immediately with `SendNow`, refreshes the client `Pawn_AchtungThinker` replica and preserves started/cancelled state on save and reload.
- Relays Clean Room, Fight Fire and portal entry through `NativeOrders` with native eligibility rechecks; preserves the vanilla/Achtung single-player branches without globally enabling Zetrith multiplayer or introducing a duplicate tick.

## Verification and limitations

Partial coverage. Host settings are authoritative, while client previews and menu availability may differ. The shared regression suite (`tests/Achtung.cs` and action-contract checks) checks installed target bindings, multiplayer branch selection, draft/force payloads, exactly one Clean Room/Fire/portal request, host replay, and portal validation. These are isolated probes, not a live multiplayer qualification. Test a host, guest, and observer using a copied save: force and cancel orders, radius drag, draft transitions, cleaning/fire/portal actions, rejection on unauthorized pawns, and a reload or late join with forced work still active.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
