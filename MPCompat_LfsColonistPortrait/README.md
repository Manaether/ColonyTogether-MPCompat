# [AE-MPCompat] - [LFS] UI Rethemed - Colonist Portrait

Compatibility add-on for [[LFS] UI Rethemed - Colonist Portrait](https://steamcommunity.com/sharedfiles/filedetails/?id=3847790828). Package ID: `mpcompat.lfs.colonistportrait`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.ColonistPortrait`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Keeps `ColonistGroups`, group/item fields, fold/hidden-pawn and title-color UI state local so host component replication does not force the same portrait layout on every player; registers group-name/icon editors and selected bar menu methods as local UI.
- Stores group layouts by authenticated player key in `LfsPortraitGroupsStore`, using the game's save component and host synchronization.
- `PawnOrderSync` stores each player's ordering in `PortraitOrderStore` (action protocol v3), isolates vanilla and LFS portrait reordering, and does not change other players' shared `Pawn_PlayerSettings.displayOrder`. Restores the personal order after reconnect, using native order as the initial baseline where no personal entry exists.
- Sends Draft All / Undraft All through a validated host batch action instead of relying on local group presentation. Actual draft states remain authoritative gameplay state.

## Verification and limitations

The shared offline suite covers accepted order subsets and payload contracts; the PlayerPreferences probe exercises different orders for the same pawn IDs, native sort/reorder hook binding, and actual Verse Scribe fixture save/reload. No live multi-seat qualification is recorded. Test two players controlling the same colony with opposite portrait order and independent groups/folds, then save/reconnect both. Verify shared draft changes and rejection for uncontrolled pawns. Personal behavior does not imply confidentiality of data inside a raw host save.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
