# [AE-MPCompat] - [LFS] UI Rethemed - Architect

**Targets** include [LFS] UI Rethemed - Architect, Schedule, Work and Gizmos.
**Package:** `mpcompat.lfs.playerpreferences`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Architect subcategories in 1.2.0

Install the same module on every client and the host, including [Common/ArchitectGroups.xml](Common/ArchitectGroups.xml). In LFS Architect, choose **Group by → Automatic**. If the tab remembers a previous grouping for Production or another category, set that category to Automatic too.

Choose **Cooking**, **Research**, **Walls**, **Doors**, **Lighting** or another section above the grid. The arrows page through available sections and **All** brings the full grid back. Only sections with currently available entries appear. When the grid is too narrow for the selector, it returns to the complete list with section headings. Explicit LFS grouping choices, search, favourites, material views, mirrored menus and the separate command column retain their normal behavior. The selection is local and temporary. No new save data or network requests are required.

The initial table uses the assignments from the Ferny config preset (Workshop 3256902751), with additional exact matches from Better Architect Menu (3563882422). We added groups for other installed content, split Orders into related actions and used Cooking for Feed. Neither Workshop item is a dependency. LFS still decides which buildings and commands are available and how dropdowns expand.

To customize the XML, move a Build (defName), Order (full type name) or Dropdown (dropdown defName) between Group elements. Keep IDs unique and list each key only once per kind. Group order controls section order. The original LFS sort applies inside each section. Unassigned cards appear in Other, or keep the native layout if there are no matches. Restart after editing. Mod updates can replace this file, so keep a copy of customizations.

The grouping adapter checks the reviewed LFS Architect assembly ID and leaves the normal view available on an unknown build or a malformed file. The view and hotkeys still use native LFS entries. Verify page navigation, narrow layouts, hotkeys, live permissions and reconnect behavior in game.

## Fixes

- Store Architect favorites and their ordering, Schedule templates, Work templates and pawn role assignments in the host save by the authenticated `PlayerKey`; restore them when the player joins.
- Keep template editing and pawn role assignments personal, including when two players control the same colony. Apply/reapply explicitly: schedules use a validated host action; work priorities use `MPCompat_LfsWork`.
- Keep actual pawn changes authoritative. Validate bounded payloads and split transport into chunks; do not adopt ambiguous preexisting shared role assignments.

## Shared Gizmo bars in 1.1.1

With [UI Rethemed Gizmos](https://steamcommunity.com/sharedfiles/filedetails/?id=3864299640) enabled, players controlling the same colony share its default, multi-selection and custom pawn bars. The host stores folder names, nesting, icons, colours, clusters, copies, visibility and order in the campaign save. Hotkeys stay local. Players in other colonies have independent bars. In ordinary cooperative play group zero shares one layout.

After each accepted edit, the host pushes the new layout to the other connected controllers in that colony. They see the change on the next UI update. Larger layouts trigger an immediate fetch through the multiplayer action API. A periodic check recovers missed messages. Spectators and other colonies are excluded.

New colonies start with empty bars. Rebuild the folders once after updating the host and all clients. Existing local bars are preserved outside multiplayer. A settings download keeps the active colony bars intact. The host accepts edits from connected controllers in the assigned colony. If two people edit at once, the first accepted version wins and the stale editor reloads that version. Each layout is limited to 256 KiB of JSON and must fit the multiplayer action transport after compression.

To test live, create a nested cluster and reorder a spell in each bar, check the second controller sees the update, then reconnect after downloading settings. Save and restart the host. Check the original order, a different colony and the local single-player layout separately.

## Installation

Copy `MPCompat_LfsPlayerPreferences` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Architect`, `LazyFridayStudio.UIRethemed.Schedule`, `LazyFridayStudio.UIRethemed.Work`, `mpcompat.lfs.core`, `mpcompat.lfs.work`.

Architect favorites and Schedule templates work independently with their respective LFS mods. For personal Work templates and pawn role assignments, enable both UI Rethemed Work and [MPCompat LFS Work](../MPCompat_LfsWork/README.md) before this add-on. Applying work priorities changes shared pawn state.

## Validation and limitations

Dedicated probe covers native fields, cache reset, role and application bindings, independent player stores, Unicode chunks via the real CT wire codec and actual Verse save/restore. Solo reconnect checks are not proof of two-player isolation. Verify opposite preferences on one colony, applying schedules and roles, forbidden pawn edits and rejoining. Players with access to the full raw save can see stored data; this is behavioral isolation, not encryption.

Follow the [shared build steps](../README.md#run-the-checks) first. The probe loads the built Colonist Portrait add-on and needs the original LFS Core, Architect, Schedule, Work, Gizmos and Colonist Portrait assemblies. With `RW_GAME` and `RW_WS` set, run these commands from the repository root.

```powershell
$env:RW_REPO = (Get-Location).Path
dotnet run --project MPCompat_LfsPlayerPreferences/Tests/Probe.csproj -c Release
dotnet run --project MPCompat_LfsPlayerPreferences/Tests/Probe.csproj -c Release -- --architect
```

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
