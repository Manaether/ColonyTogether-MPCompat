# [AE-MPCompat] - [LFS] UI Rethemed - Wildlife

In 1.0.1 pending hunt and tame marks are visible only in the originating game, player slot and colony. Switching colonies or becoming an observer restores the authoritative display. Ordinary rows without a pending preview skip the roster lookup.

**Target:** [[LFS] UI Rethemed - Wildlife](https://steamcommunity.com/sharedfiles/filedetails/?id=3828731834).
**Package:** `mpcompat.lfs.wildlife`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Route Hunt and Tame actions from `WildlifeActions.Mark` through the host's validated `SetWildlifeMark` action.
- Display optimistic designation state through `WildlifeData.Read` immediately, including rapid toggles, without changing authoritative jobs on the client.
- Call `WildlifeData.SetDirty` when replicated designations arrive.

## Installation

Copy `MPCompat_LfsWildlife` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Wildlife`.

## Validation and limitations

Included in the shared build/regression workflow; no three-seat live qualification documented. Internal CT wildlife ownership checks are version-sensitive. Test guest hunt/tame, rapid toggles, foreign map refusal, actual designations and late join/save-reload.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
