# [MPCompat] UI Rethemed - Assign

Compatibility add-on for [[LFS] UI Rethemed - Assign](https://steamcommunity.com/sharedfiles/filedetails/?id=3852278467). Package ID: `mpcompat.lfs.assign`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Assign`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Filters the `PolicyKind.Policies` getters for apparel, food, drugs and reading through the optional `PolicyBridge` so policy pickers/listing respect the current colony's visibility.
- Registers `AssignHelp` locally to avoid synchronizing help-window presentation.
- Uses `ColonyPolicyVisibility` / `ColonyPolicies` via reflection when available; the original path is retained if the bridge is absent.

## Verification and limitations

The shared offline suite checks all four installed policy getter signatures, private bridge bindings and filter parity with the other LFS policy modules. It does not simulate applying policies over the network. The internal query API is version-sensitive. Test different policy sets on two colonies, assigning/renaming an owned policy, rejecting an unauthorized pawn or policy, and late join/save-reload with matching builds.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
