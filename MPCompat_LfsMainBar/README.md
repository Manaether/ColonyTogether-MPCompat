# [AE-MPCompat] - [LFS] UI Rethemed - Main Bar

Compatibility add-on for [[LFS] UI Rethemed - Main Bar](https://steamcommunity.com/sharedfiles/filedetails/?id=3826865706). Package ID: `mpcompat.lfs.mainbar`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.MainBar`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Registers `ButtonColorPicker`, `IconPicker`, `ScenarioWindow` and `SearchCard` as local UI windows.
- Uses the optional `ClockSpeedBridge` to display the active colony's own clock speed through `ColonyClockOwnSpeed.Speed()` in `BarControls.get_CurrentSpeed`.
- Replaces `GenDate.DaysPassed` calls in `DateCard.Set` and `BarControls.DateTip` with ColonyTogether's `DaysPassedSinceSettle` in the appropriate session context. Date and speed presentation therefore follow the colony rather than an unrelated global clock.

## Verification and limitations

The shared offline suite checks the internal clock bridge binding and installed date/tooltip signatures. The internal speed query is not public API v11; when unavailable, the remaining window rules and date hooks still install. Test separate clock speeds, pauses, date displays after colony creation/map switches, and reconnect, including host and guest views. This is a display correction, not a replacement for ColonyTogether's clock controls or save system.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
