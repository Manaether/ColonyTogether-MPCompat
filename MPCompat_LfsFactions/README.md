# [AE-MPCompat] - [LFS] UI Rethemed - Factions

Compatibility add-on for [[LFS] UI Rethemed - Factions](https://steamcommunity.com/sharedfiles/filedetails/?id=3832850311). Package ID: `mpcompat.lfs.factions`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Factions`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- During ColonyTogether sessions, replaces `Faction.IsPlayer` tests in `FactionData`, `FactionList`, `FactionsTab` and `FactionCentre.BuildRelations` with a comparison against the current `Faction.OfPlayerSilentFail`.
- This keeps the other player colonies visible in the themed faction list and relations display instead of hiding every player faction as though it were the local one.
- Preserves normal behavior outside multiplayer; this is a display scope correction, not a new diplomacy action protocol.

## Verification and limitations

Partial coverage. The offline suite checks the installed `FactionCentre.BuildRelations` comparison site. ColonyTogether's custom multi-colony diplomacy buttons from the vanilla Factions tab are not reproduced in LFS. Test visibility of other colonies, relations, and diplomacy controls against the vanilla interface on host and guest. Do not treat the display fix as full diplomacy compatibility.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
