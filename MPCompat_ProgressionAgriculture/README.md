# [MPCompat] Progression: Agriculture - Colony Seed Unlocks

**Target:** [Progression: Agriculture](https://steamcommunity.com/sharedfiles/filedetails/?id=3418017359).
**Package:** `mpcompat.progressionagriculture`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Store crop unlocks in the host save per ColonyTogether ownership group, not globally, not by player slot or individual map. Cohabitants and another colony map in the same group share progress.
- Resolve the actual opening pawn and owner when processing seed bundles; scope crop checks in sowing, plant pickers and applicable recipe queries. Duplicate bundles do not grant a second unlock.
- Keep different owner groups independent; never attribute legacy global unlocks to an arbitrary colony. Coordinate with `MPCompat_LfsPlants` when installed.

## Installation

Copy `MPCompat_ProgressionAgriculture` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `ferny.progressionagriculture`, `mpcompat.lfs.plants`.

## Validation and limitations

Dedicated probe checks installed ownership and crop field bindings, duplicate/unknown-group rejection, independent unlock maps, real Verse Scribe round-trip and scoped lazy enumeration/job context. Solo reconnect was checked by the pack owner; actual multi-seat testing remains required. Check mixed group selection, greenhouse/hydroponics, seed transfers, duplicate bundles, shared maps and save/late join. Per-group letter notifications are not yet implemented.

Dedicated offline regression: `dotnet run --project MPCompat_ProgressionAgriculture/tests/Probe.csproj -c Release` (from the repository root; set RW_GAME/RW_WS for your Steam library as needed).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
