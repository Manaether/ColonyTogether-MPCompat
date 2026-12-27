# [MPCompat] UI Rethemed - Research

**Target:** [[LFS] UI Rethemed - Research](https://steamcommunity.com/sharedfiles/filedetails/?id=3856674104).
**Package:** `mpcompat.lfs.research`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** compatible (see [compat.json](compat.json)).

## Fixes

- Override LFS multiplayer-active pause gating to prevent forced pause and register six research popup windows as local.
- Keep queues in `LfsResearchColonyQueues` by colony and scope host queue ticks to their owners. Route all 13 queue actions through a validated `ColonyScope` host action with immediate `SendNow` replication.
- Use native `HostOwn` ownership and `CheatAccess` for developer actions, rather than allowing unrestricted client changes.

## Installation

Copy `MPCompat_LfsResearch` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Research`.

## Validation and limitations

Offline root probes check native HostOwn and developer permissions, separate primary and guest queues, ambiguous ownership fallback and queue revision refresh. Live multi-seat verification is pending: independent queues, client reorder/start/stop, developer refusal, pause and reconnect. This module is not a general Tech Advancing compatibility patch.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
