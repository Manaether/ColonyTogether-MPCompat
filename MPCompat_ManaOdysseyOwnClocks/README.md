# [MPCompat] MANA ODYSSEY - Own Clocks

**Target:** [MANA ODYSSEY](https://steamcommunity.com/sharedfiles/filedetails/?id=3846855664).
**Package:** `mpcompat.manaodyssey.ownclocks`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Clamp `CompManaCast` mana to the range 0–MaxMana and use non-negative elapsed ticks.
- Repair already-negative saved mana on the host or in single player during load, never by client-side mutation.
- Resolve the pawn's map-specific OwnClocks tick for mana and spell cooldowns when the complete native clock API is available.

## Guest casting in 1.1.0

Mana Odyssey 1.0.5.1 stores each cast in a per-pawn table keyed by job ID. Relaying the job alone can lose the spell when the server starts it. The bundled ColonyTogether 0.63 handler skips this particular Mana Odyssey assembly.

The fallback runs only for that build when the official cast hook is absent. The guest aims locally from the normal button or Spellbook. The server checks the acting player, pawn, map, learned spell or equipped artefact, ability to cast and targets, then calls the native order method once. The server owns the job and spell context. Invalid orders report a reason to the requester. A successful order can still be interrupted in play.

The fallback leaves forged spells and developer previews alone. It does not implement held-spell steering, visual replication or the other bundled multiplayer features. Check for “Guest spell orders enabled” on both seats when testing this build.

## Installation

Copy `MPCompat_ManaOdysseyOwnClocks` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `JellyCreative.AManaOdyssey`.

## Validation and limitations

Root probes check the optional clock bridge against installed CT. That bridge uses reflection because v11 does not directly expose per-colony OwnClocks ticks; it does not replace the official ManaOdysseyMultiplayer add-on for Spellforge/Council/windows. Verify mana regeneration and cooldowns across colonies running at different speeds, reconnect and load.

With RW_GAME and RW_WS set, run `dotnet run --project MPCompat_ManaOdysseyOwnClocks/tests/Probe.csproj -c Release` for casting checks.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
