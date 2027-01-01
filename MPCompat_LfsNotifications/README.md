# [AE-MPCompat] - [LFS] UI Rethemed - Notifications

Compatibility add-on for [[LFS] UI Rethemed - Notifications](https://steamcommunity.com/sharedfiles/filedetails/?id=3827650605). Package ID: `mpcompat.lfs.notifications`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Notifications`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Filters Letters and, where `messagesWithAlerts` is enabled, Messages before the LFS priority-800 GUI patches; restores the temporarily scoped lists afterward.
- Filters alert visibility before themed `AlertRows.BeginReadout` / `AlertsHeight`, using high-priority UI-scoped prefixes so another colony's alerts do not appear in the themed readout.
- Filters Calendar / Due Soon events and quest/map enumeration for each player, using the optional `NotificationBridge` for ColonyTogether visibility checks.
- Starting with **1.1.0**, if a guest has a visitor join request or another quest choice open and its notification disappears locally, the guest asks the host whether the same letter is still available to that player. The host checks both IDs, visibility, timeouts and the game's own eligibility rules. No query runs while the letter is visible.

The check applies to open choice dialogs on the recorded ColonyTogether 0.64 build. It leaves answers and deadlines to the game and ColonyTogether. It never restores a dismissed letter or changes a save. Opening an ordinary quest notice still clears the notice and takes you to the Quests tab.

While the notification is missing, a positive answer is rechecked every four seconds. A negative answer returns control to ColonyTogether's usual closing rule. A transport error gets one retry. A request without a reply stops holding the window after 30 seconds.

## Verification and limitations

In 1.1.1 a guest who changes colony, disconnects or becomes a spectator while a quest choice is open loses that opening even if its letter is still listed locally. Switching back during the game's close delay requires a fresh opening. Other controllers keep their own valid dialogs. This does not answer or dismiss the shared quest.

With the build environment configured, run `dotnet run --project MPCompat_LfsNotifications/Tests/Probe.csproj -c Release` from the repository root. The probe loads the installed CT and LFS assemblies, verifies the hooks, and simulates separate host and guest letter lists. The network, visitor eligibility and player visibility are simulated.

For a live check, sync the same build and LFS Notifications on the server and each client. Open an eligible visitor's letter as a guest and leave it open across several updates. Verify that only authorized players see the offer, that one response resolves it, and that a real departure or timeout still closes it.

Partial coverage. The shared offline suite checks notification bridge bindings for alert begin/restore, message visibility, owned alert targets and quests. No three-seat live qualification is recorded. Untargeted letters, alerts and dismissals rely on internal reflection (a public fallback is available where possible), because API v11 lacks the relevant public queries. Test local and shared incidents, non-targeted alerts/messages, dismissals and calendar entries across host, guest and observer with save/reload/late join. Not ready for upstream integration that requires a fully public API until those queries are exposed.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
