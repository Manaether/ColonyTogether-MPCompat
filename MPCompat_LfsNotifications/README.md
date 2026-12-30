# [AE-MPCompat] - [LFS] UI Rethemed - Notifications

Compatibility add-on for [[LFS] UI Rethemed - Notifications](https://steamcommunity.com/sharedfiles/filedetails/?id=3827650605). Package ID: `mpcompat.lfs.notifications`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Notifications`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Filters Letters and, where `messagesWithAlerts` is enabled, Messages before the LFS priority-800 GUI patches; restores the temporarily scoped lists afterward.
- Filters alert visibility before themed `AlertRows.BeginReadout` / `AlertsHeight`, using high-priority UI-scoped prefixes so another colony's alerts do not appear in the themed readout.
- Filters Calendar / Due Soon events and quest/map enumeration for each player, using the optional `NotificationBridge` for ColonyTogether visibility checks.

## Verification and limitations

Partial coverage. The shared offline suite checks notification bridge bindings for alert begin/restore, message visibility, owned alert targets and quests. No three-seat live qualification is recorded. Untargeted letters, alerts and dismissals rely on internal reflection (a public fallback is available where possible), because API v11 lacks the relevant public queries. Test local and shared incidents, non-targeted alerts/messages, dismissals and calendar entries across host, guest and observer with save/reload/late join. Not ready for upstream integration that requires a fully public API until those queries are exposed.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
