# [AE-MPCompat] - [LFS] UI Rethemed - Animals

Compatibility add-on for [[LFS] UI Rethemed - Animals](https://steamcommunity.com/sharedfiles/filedetails/?id=3831602102). Package ID: `mpcompat.lfs.animals`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Animals`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Registers `AnimalsHelp`, `AutoSlaughterWindow` and `RenameWindow` as local UI windows to avoid mirroring their interface state.
- Filters food policy choices in batch changes, including lists already wrapped by ColonyTogether.
- Retains normal behavior when the multiplayer bridge is unavailable instead of hard-depending on internal ColonyTogether types.

With separate colonies enabled, the menus hide retired copies and original templates that already have a usable local copy. Shared custom policies remain available. No policy records are deleted or reassigned.

## Verification and limitations

Run the shared probe with `--policies` for the ownership and display checks.

The shared offline regression suite checks the three window types, installed policy bridge bindings and filter parity with the other LFS policy add-ons. This is coverage of the listed hooks, not a completed multi-seat test. The internal policy queries are not public API v11 and may change. Test two colonies with separate food policies, a shared animal context, rename/auto-slaughter behavior, and reconnect; verify guest actions affect only permitted animals.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
