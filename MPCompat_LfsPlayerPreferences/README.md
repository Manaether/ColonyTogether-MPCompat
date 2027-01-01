# [AE-MPCompat] - [LFS] UI Rethemed - Architect

In 1.3.1 the guest checks the current colony assignment again before applying a Gizmo reply. A reply received after a colony change, disconnect or switch to spectator cannot overwrite the visible layout. Personal favorites and private templates keep their existing storage.

**Targets** include [LFS] UI Rethemed - Architect, Schedule, Work and Gizmos.
**Package:** `mpcompat.lfs.playerpreferences`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

Version 1.3.0 loads the default Gizmo bar and a small index of custom bars on join. Multi-selection and individual pawn bars load when needed. Back up the campaign and update the host and every client together before loading. The host splits each colony's previous layout on first access, including disabled custom bars. Once saved, the split records require the new build. Restore the backup if reverting to 1.2.2.

Version 1.2.2 keeps each player's Architect wheel and order in the host save, even when two players control the same colony. Downloading shared settings cannot seed or replace the multiplayer wheel. A new player starts empty. Existing wheels load as last saved, including any earlier overwrites. Solo play uses the native LFS settings.

Version 1.2.1 removed the custom Architect buttons and grouping file. LFS Architect can follow Better Architect Menu directly when it is installed with Architect Icons. Existing personal favourites and shared Gizmo layouts continue to sync. If you update manually, replace the previous mod folder to remove the obsolete grouping file.

## Fixes

- Store Architect favorites and their ordering, Schedule templates, Work templates and pawn role assignments in the host save by the authenticated `PlayerKey`; restore them when the player joins.
- Keep template editing and pawn role assignments personal, including when two players control the same colony. Apply/reapply explicitly: schedules use a validated host action; work priorities use `MPCompat_LfsWork`.
- Keep actual pawn changes authoritative. Validate bounded payloads and split transport into chunks; do not adopt ambiguous preexisting shared role assignments.

## Shared Gizmo bars

With [UI Rethemed Gizmos](https://steamcommunity.com/sharedfiles/filedetails/?id=3864299640) enabled, players controlling the same colony share its default, multi-selection and custom pawn bars. The host stores folder names, nesting, icons, colours, clusters, copies, visibility and order in the campaign save. Hotkeys stay local. Players in other colonies have independent bars. In ordinary cooperative play group zero shares one layout.

Each bar has its own revision. Editing one copy of a template leaves other copies intact. The host notifies other controllers of a change. Visible bars update live, with a separate fetch for large changes. Dormant bars wait until selected. A periodic revision check recovers missed messages. If two people edit the same revision, the first accepted edit wins and the stale editor reloads that bar. Spectators and other colonies are excluded.

New colonies start with empty bars. Existing local bars are preserved outside multiplayer. A settings download keeps the active colony bars intact. Each bar can hold up to 256 KiB of JSON and must fit within 27,968 characters after compression and Base64 encoding. Keep some room for future edits.

To test live, create a nested cluster and reorder a spell in each bar, check the second controller sees the update, then reconnect after downloading settings. Save and restart the host. Check the original order, a different colony and the local single-player layout separately.

## Installation

Copy `MPCompat_LfsPlayerPreferences` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Architect`, `LazyFridayStudio.UIRethemed.Schedule`, `LazyFridayStudio.UIRethemed.Work`, `mpcompat.lfs.core`, `mpcompat.lfs.work`.

Architect favorites and Schedule templates work independently with their respective LFS mods. For personal Work templates and pawn role assignments, enable both UI Rethemed Work and [MPCompat LFS Work](../MPCompat_LfsWork/README.md) before this add-on. Applying work priorities changes shared pawn state.

## Validation and limitations

Dedicated probe covers native fields, cache reset, role and application bindings, independent player stores, Unicode chunks via the real CT wire codec and actual Verse save/restore. The offline wheel probe uses the installed LFS UI with simulated multiplayer callbacks. It checks settings replacement, missing profiles, late replies, star, drag, clear and reconnect. For a live check, give two controllers different wheels of equal size, download settings and reconnect after a host save. Compare both orders and confirm Gizmo folders are still shared. Verify opposite preferences on one colony, applying schedules and roles, forbidden pawn edits and rejoining. Players with access to the full raw save can see stored data; this is behavioral isolation, not encryption.

Follow the [shared build steps](../README.md#run-the-checks) first. The probe loads the built Colonist Portrait add-on and needs the original LFS Core, Architect, Schedule, Work, Gizmos and Colonist Portrait assemblies. With `RW_GAME` and `RW_WS` set, run these commands from the repository root.

```powershell
$env:RW_REPO = (Get-Location).Path
dotnet run --project MPCompat_LfsPlayerPreferences/Tests/Probe.csproj -c Release
```

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
