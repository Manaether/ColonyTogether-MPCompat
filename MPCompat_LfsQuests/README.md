# [AE-MPCompat] - [LFS] UI Rethemed - Quests

**Target:** [[LFS] UI Rethemed - Quests](https://steamcommunity.com/sharedfiles/filedetails/?id=3829391880).
**Package:** `mpcompat.lfs.quests`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Enable the themed **My colony** toggle by default for each multiplayer game, preserving manual opt-out when reopening the tab.
- Synchronize with `ColonyQuestOverview.OwnOnly`; apply `Visible` before page refresh to all quest pages/counts and append colony/shared affiliation labels to names.
- Suppress the stray vanilla checkbox and guard dismiss/delete actions by colony ownership.

## Installation

Copy `MPCompat_LfsQuests` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Quests`.

## Validation and limitations

Root offline probes exercise unavailable/throwing bridge, authorized versus foreign dismiss, refresh order, single-player preservation and opt-out. The optional `QuestBridge` uses native CT reflection because v11 has no public quest-overview filter API. Verify host, guest and observer with owned/shared quests, save/load, counts and permission refusal.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
