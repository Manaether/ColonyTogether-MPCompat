# [AE-MPCompat] - [LFS] UI Rethemed - Assign

Compatibility add-on for [[LFS] UI Rethemed - Assign](https://steamcommunity.com/sharedfiles/filedetails/?id=3852278467). Package ID: `mpcompat.lfs.assign`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Assign`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Filters the Assign picker, tray, Manage Policies list and initial selection. Assign and Manage Policies reuse filtered rows across draws while the game, colony, defaults, policy references, IDs, order, owner settings and template links still match. ColonyTogether's upstream checks and the policy database remain intact. Undo and duplicate-name checks keep the full database.
- Registers `AssignHelp` locally to avoid synchronizing help-window presentation.
- Uses `ColonyPolicyVisibility` / `ColonyPolicies` via reflection when available; the original path is retained if the bridge is absent.

With separate colonies enabled, the menus hide retired copies and original templates that already have a usable local copy. Shared custom policies remain available. No policy records are deleted or reassigned.

## Verification and limitations

Run `Tests/Run.ps1` for repeated display reads, same-size edits, colony switching and reconnects. Its benchmark measures the display filter in isolation. Run the shared probe with `--policies` for the ownership and display checks.

The shared offline suite checks all four installed policy getter signatures, private bridge bindings and filter parity with the other LFS policy modules. It does not simulate applying policies over the network. The internal query API is version-sensitive. Test different policy sets on two colonies, assigning/renaming an owned policy, rejecting an unauthorized pawn or policy, and late join/save-reload with matching builds.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
