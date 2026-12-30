# [AE-MPCompat] - [LFS] UI Rethemed - Inspector Tabs

Compatibility add-on for [[LFS] UI Rethemed - Inspector Tabs](https://steamcommunity.com/sharedfiles/filedetails/?id=3825029855). Package ID: `mpcompat.lfs.inspectortabs`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.InspectorTabs`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Keeps `HealthFolds`, pawn-fold and part-fold presentation local; registers `GearCompareWindow` and selected health, gear, bio and social menu-building methods as local UI.
- Relays `GearStrip.Order`, `Cancel`, `OrderItem` and `CancelItem` via one validated host action, with map/control, spawn and gear eligibility checks. Publishes `GearStripItems` changes promptly through `SendNow` and refreshes the client presentation.
- Filters `HealthTab.OpenFoodMenu` for the active colony, including lists already wrapped by ColonyTogether.

With separate colonies enabled, the menus hide retired copies and original templates that already have a usable local copy. Shared custom policies remain available. No policy records are deleted or reassigned.

## Verification and limitations

Run the shared probe with `--policies` for the ownership and display checks.

The shared offline suite checks bridge binding and filter parity, GearStrip precondition signatures, and action contracts. No full multi-seat qualification is recorded. Policy visibility uses internal reflection because API v11 lacks the relevant public query. Test selected item strip/cancel, whole strip, health menu/food policies and gear comparison with owned, shared and foreign pawns; verify server state, prompt update and reconnect. Local menu registration is not itself evidence that every modded action in the menu is relayed.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
