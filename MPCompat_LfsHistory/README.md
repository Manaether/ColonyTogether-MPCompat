# [AE-MPCompat] - [LFS] UI Rethemed - History

Compatibility add-on for [[LFS] UI Rethemed - History](https://steamcommunity.com/sharedfiles/filedetails/?id=3830774158). Package ID: `mpcompat.lfs.history`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.History`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- The Graph page and wealth comparison use ColonyTogether’s saved recorder groups for the colony being viewed. Switching colonies or receiving new data refreshes the chart selection. Players sharing a colony see the same history.
- The host records separate ideology and relations lines from the first active sample and then on the LFS hourly schedule. These lines persist in the existing game component. Previously combined lines are preserved for solo play. Their missing ownership cannot be reconstructed.

- Substitutes per-colony `StatsRecord` view during `StatisticsPage.Cards`, filters the archive during `ArchivePage.Draw`, and substitutes `ColonyTales` for `GraphPage.Draw` and `StatisticsPage.Build`, restoring previous scoped state on exit.
- Filters combat records and combat graph events using map/threat ownership tracked and persisted by `LfsHistoryColonyData`; scopes combat snapshots, begin/follow events and pawn-pair capture.
- Scopes host `WorkRecord.GameComponentTick` and relevant colonist enumeration for work and summary pages to the appropriate colony.
- Uses `HistoryBridge` for optional internal ColonyTogether history, notification, tale and faction queries.

## Verification and limitations

Partial coverage. Offline checks exercise map/threat ownership record semantics, including valid faction ID zero and rejection of missing owners; actual live history isolation is not yet qualified. With `RW_WS` and `RW_GAME` set, run `dotnet run --project tests/Probe.csproj -c Release` from this folder to check screen ownership, stale selections, host sampling and saved lines. The internal reflection queries may change. Test two colonies with different work, stats, raids and relations; check cards, archive, graphs and combat list before/after save/reload and after switching colony.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
