# [MPCompat] MANA ODYSSEY - Own Clocks

**Target:** [MANA ODYSSEY](https://steamcommunity.com/sharedfiles/filedetails/?id=3846855664).
**Package:** `mpcompat.manaodyssey.ownclocks`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Clamp `CompManaCast` mana to the range 0–MaxMana and use non-negative elapsed ticks.
- Repair already-negative saved mana on the host or in single player during load, never by client-side mutation.
- Resolve the pawn's map-specific OwnClocks tick for mana and spell cooldowns when the complete native clock API is available.

## Installation

Copy `MPCompat_ManaOdysseyOwnClocks` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `JellyCreative.AManaOdyssey`.

## Validation and limitations

Root probes check the optional clock bridge against installed CT. That bridge uses reflection because v11 does not directly expose per-colony OwnClocks ticks; it does not replace the official ManaOdysseyMultiplayer add-on for Spellforge/Council/windows. Verify mana regeneration and cooldowns across colonies running at different speeds, reconnect and load.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
