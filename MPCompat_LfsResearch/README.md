# [AE-MPCompat] - [LFS] UI Rethemed - Research

**Target:** [[LFS] UI Rethemed - Research](https://steamcommunity.com/sharedfiles/filedetails/?id=3856674104).
**Package:** `mpcompat.lfs.research`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** compatible (see [compat.json](compat.json)).

## Fixes

- Override LFS multiplayer-active pause gating to prevent forced pause and register six research popup windows as local.
- Keep queues in `LfsResearchColonyQueues` by colony and scope host queue ticks to their owners. Route all 13 queue actions through a validated `ColonyScope` host action with immediate `SendNow` replication.
- A dedicated server can have no colony assigned to player slot zero. Version 1.0.1 uses ColonyTogether's saved primary research faction when the queue owner is missing. Existing saved queue owners are preserved. A single player faction is sufficient when there is no primary ID. Ambiguous assignments remain blocked.
- Check the requesting player’s settlement and the active research manager before changing a queue. Skip ticks for secondary factions whose manager is still loading. Developer actions still require Dev Mode and the server's cheat permission.
- Guest queue requests include the expected settlement group and faction. A reassignment while a request is in transit causes the host to reject it. The queue stays shared across maps of the same faction.

## Installation

Version 1.1.0 uses queue action version 2. Update the server and every client together before testing. The new fields identify the original settlement group and faction. Saved queues keep their existing format.

Copy `MPCompat_LfsResearch` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Research`.

The research queue action now uses wire version 2. Update the host and all clients together. Existing queue saves remain compatible.

## Validation and limitations

Queue ownership uses ColonyTogether 0.63’s internal research and settlement records. After updating ColonyTogether, repeat the [dedicated server checks](../THREE-COLONIES-TESTS.md#dedicated-research-queues) with a guest placing the first order. If ownership is ambiguous or a separate research manager is still loading, the host refuses the change to protect the other colony’s queue.

With RW_GAME and RW_WS set, run `dotnet run --project MPCompat_LfsResearch/tests/Probe.csproj -c Release` to check a guest-first request on a dedicated server without a slot-zero colony. The probe uses a simulated game and the installed LFS and ColonyTogether assemblies. Root probes also check ownership fallback and revision refresh. Live multi-seat verification is pending: independent queues, client reorder/start/stop, developer refusal, pause and reconnect. This module is not a general Tech Advancing compatibility patch.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
