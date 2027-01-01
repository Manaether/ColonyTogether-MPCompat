# [AE-MPCompat] - [LFS] UI Rethemed - Work

In 1.0.1 pending work schedule edits are visible only in the originating game, player slot and colony. Switching colonies or becoming an observer restores the authoritative display. Ordinary rows without a pending preview skip the roster lookup.

**Target:** [[LFS] UI Rethemed - Work](https://steamcommunity.com/sharedfiles/filedetails/?id=3835296643).
**Package:** `mpcompat.lfs.work`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Relay complete 24-hour work priority schedules and whole-day priority edits, removal, undo and rescaling through a host action that validates the previous schedule.
- Preview pending edits locally and leave authoritative pawn state on the host. Keep `WorkTemplate.MadeFrom` local on clients.
- Use action version 2; private templates/role labels are handled separately by `MPCompat_LfsPlayerPreferences`.

## Installation

Copy `MPCompat_LfsWork` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Work`.

## Validation and limitations

Root offline probes validate 24-hour arrays and bounds (0–9), reject malformed schedules, and exercise compatibility contracts. Live host/guest/observer save/reload and late join remain required. Test explicit reapply, undo, removal and future-hour changes; do not assume all LFS work UI is synchronized.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
