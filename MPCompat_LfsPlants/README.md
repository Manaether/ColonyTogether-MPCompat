# [AE-MPCompat] - [LFS] UI Rethemed - Plants

In 1.0.1 pending crop selections are visible only in the originating game, player slot and colony. Switching colonies or becoming an observer restores the authoritative display. Ordinary rows without a pending preview skip the roster lookup.

**Target:** [[LFS] UI Rethemed - Plants](https://steamcommunity.com/sharedfiles/filedetails/?id=3854696459).
**Package:** `mpcompat.lfs.plants`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Open the native `PlantPicker` directly on the client and register it as a local window (no mirrored popup).
- Preserve `Command_SetPlantToGrow.IsPlantAvailable`, including Progression: Agriculture's seed restrictions.
- Relay `SetPlantForZones` and `SetPlantForThings` to the host with ownership checks; preview the requested crop immediately using the optimistic plant ledger. Reject/roll back failed requests without overwriting newer edits.

## Installation

Copy `MPCompat_LfsPlants` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `ferny.progressionagriculture`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Plants`.

## Validation and limitations

Root offline probes cover the native bindings and optimistic crop rollback across batches. Verify zone and hydroponic changes as guest, rapid switching, mixed selections, foreign ownership and late join. Internal CT zone ownership hooks are version-sensitive.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
