# [AE-MPCompat] - [LFS] UI Rethemed - Ideology

Compatibility add-on for [[LFS] UI Rethemed - Ideology](https://steamcommunity.com/sharedfiles/filedetails/?id=3834172773). Package ID: `mpcompat.lfs.ideology`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Ideology`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Registers the `GridPicker` as a local window, preserving its client-side interface state.
- Rewrites the `Find.Maps` enumeration sites in `IdeoData.Places`, `Styles`, `Rituals` and `AnytimeTarget` so other players' colony maps do not appear in the local ideology UI.
- Retains the normal list for non-multiplayer use. This narrows the available UI data; native ColonyTogether continues to handle actual gameplay authority.

## Verification and limitations

Partial coverage. The shared offline suite checks the four map enumeration call sites in the installed LFS assembly. It does not prove that all rituals work correctly over the network. The `IdeoHistory` TrendBook ritual and believer events still aggregate globally. Test different ideologies and ritual sites on two colonies, view targets, start a valid ritual, reject an inaccessible target, and compare TrendBook after saving/rejoining.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
