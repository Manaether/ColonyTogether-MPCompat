# [MPCompat] LFS Player Preferences

**Target:** LFS UI Rethemed Architect, Schedule and Work, plus Core.
**Package:** `mpcompat.lfs.playerpreferences`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Store Architect favorites and their ordering, Schedule templates, Work templates and pawn role assignments in the host save by the authenticated `PlayerKey`; restore them when the player joins.
- Keep template editing and pawn role assignments personal, including when two players control the same colony. Apply/reapply explicitly: schedules use a validated host action; work priorities use `MPCompat_LfsWork`.
- Keep actual pawn changes authoritative. Validate bounded payloads and split transport into chunks; do not adopt ambiguous preexisting shared role assignments.

## Installation

Copy `MPCompat_LfsPlayerPreferences` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Architect`, `LazyFridayStudio.UIRethemed.Schedule`, `LazyFridayStudio.UIRethemed.Work`, `mpcompat.lfs.core`, `mpcompat.lfs.work`.

Architect favorites and Schedule templates work independently with their respective LFS mods. For personal Work templates and pawn role assignments, enable both UI Rethemed Work and [MPCompat LFS Work](../MPCompat_LfsWork/README.md) before this add-on. Applying work priorities changes shared pawn state.

## Validation and limitations

Dedicated probe covers native fields, cache reset, role and application bindings, independent player stores, Unicode chunks via the real CT wire codec and actual Verse save/restore. Solo reconnect checks are not proof of two-player isolation. Verify opposite preferences on one colony, applying schedules and roles, forbidden pawn edits and rejoining. Players with access to the full raw save can see stored data; this is behavioral isolation, not encryption.

Follow the [shared build steps](../README.md#run-the-checks) first. The probe loads the built Colonist Portrait add-on and needs the original LFS Core, Architect, Schedule, Work and Colonist Portrait assemblies. With `RW_GAME` and `RW_WS` set, run these commands from the repository root.

```powershell
$env:RW_REPO = (Get-Location).Path
dotnet run --project MPCompat_LfsPlayerPreferences/Tests/Probe.csproj -c Release
```

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
