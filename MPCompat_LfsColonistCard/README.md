# [AE-MPCompat] - [LFS] UI Rethemed - Colonist Card

Compatibility add-on for [[LFS] UI Rethemed - Colonist Card](https://steamcommunity.com/sharedfiles/filedetails/?id=3828206639). Package ID: `mpcompat.lfs.colonistcard`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.ColonistCard`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Filters apparel, food and drug choices in `PawnPolicies.All` and the separate `CareButtons.FoodOptions` menu. The current policy must be visible to the active colony.
- Scopes `PolicyMenu.Sections` to the actual pawn under inspection. Nested policy menus restore the previous pawn on exit, including through the Harmony finalizer, rather than borrowing a stale selection's scope.
- Uses ColonyTogether's `ColonyPolicyVisibility` and `ColonyPolicies` internal query bridge; falls back safely when it is unavailable.

With separate colonies enabled, the menus hide retired copies and original templates that already have a usable local copy. Shared custom policies remain available. No policy records are deleted or reassigned.

## Verification and limitations

Run the shared probe with `--policies` for the ownership and display checks.

Offline tests cover native menu signature, nested scope entry/restoration, bridge binding and filter parity. No full multiplayer qualification is recorded. Test a pawn owned by each of two colonies and a shared-colony selection; confirm policy visibility, permitted policy changes and foreign-pawn restrictions after reconnect. The internal API bridge is subject to upstream changes.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
