# [MPCompat] LFS Player Preferences

**Target:** LFS UI Rethemed Architect, Schedule and Work, plus Core.
**Package:** `mpcompat.lfs.playerpreferences`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Store Architect favorites and their ordering, Schedule templates, Work templates and role labels in the host save by the authenticated `PlayerKey`; restore them when the player joins.
- Keep template editing and role labels personal, including when two players control the same colony. Apply/reapply explicitly: schedules use a validated host action; work priorities use `MPCompat_LfsWork`.
- Keep actual pawn changes authoritative. Validate bounded payloads and split transport into chunks; do not adopt ambiguous preexisting shared role assignments.

## Installation

Copy `MPCompat_LfsPlayerPreferences` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `LazyFridayStudio.UIRethemed.Core`, `LazyFridayStudio.UIRethemed.Architect`, `LazyFridayStudio.UIRethemed.Schedule`, `LazyFridayStudio.UIRethemed.Work`, `mpcompat.lfs.core`, `mpcompat.lfs.work`.

## Validation and limitations

Dedicated probe covers native fields, cache reset, role and application bindings, independent player stores, Unicode chunks via the real CT wire codec and actual Verse save/restore. Solo reconnect checks are not proof of two-player isolation. Verify opposite preferences on one colony, applying schedules and roles, forbidden pawn edits and rejoining. Players with access to the full raw save can see stored data; this is behavioral isolation, not encryption.

Dedicated offline regression: `dotnet run --project MPCompat_LfsPlayerPreferences/tests/Probe.csproj -c Release` (from the repository root; set RW_GAME/RW_WS for your Steam library as needed).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
