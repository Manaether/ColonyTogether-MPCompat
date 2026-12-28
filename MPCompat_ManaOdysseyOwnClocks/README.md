# [MPCompat] MANA ODYSSEY - Own Clocks

**Target:** [MANA ODYSSEY](https://steamcommunity.com/sharedfiles/filedetails/?id=3846855664).
**Package:** `mpcompat.manaodyssey.ownclocks`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Clamp `CompManaCast` mana to the range 0–MaxMana and use non-negative elapsed ticks.
- Repair already-negative saved mana on the host or in single player during load, never by client-side mutation.
- Resolve the pawn's map-specific OwnClocks tick for mana and spell cooldowns when the complete native clock API is available.

## Summon casting in 1.2.1

Manual casts by a summoned pawn use a separate command. In 1.2.0 a guest could see the Sproutling’s Healing Sap circle and start a local cooldown without sending the order to the host. This update enables ColonyTogether’s bundled summon handler on the same verified builds. It forwards manual casts and auto-cast toggles for all Mana Odyssey summons. ColonyTogether checks control of the summon and its master, the learned summon spell, cooldown, map, range, line of sight and ally targeting. Mana Odyssey still schedules and applies the spell.

Check for “Native ColonyTogether summon orders and auto-cast enabled” on both sides. A failed summon registration removes only the summon hooks and logs a warning.

## Native spell support in 1.2.0

Mana Odyssey 1.0.5.1 stores cast context by job ID. ColonyTogether 0.63's bundled Mana Odyssey module skips the installed build during startup. Version 1.1.0 used a separate order relay, which left guests without the native visual channels.

Version 1.2.0 removes that relay. For the verified pair of assemblies, the add-on supplies the bindings skipped by the native installer. ColonyTogether handles CastSpell v3, held spells, temporary effects and persistent auras. The add-on leaves the spell button alone. It uses Harmony in memory and leaves the Workshop files and shared Council compatibility list unchanged. Other builds use their own upstream support. This change does not enable unrelated features such as Council or Spellforge management.

## Installation

Stop the game and server. Replace the complete `MPCompat_ManaOdysseyOwnClocks` folder to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `JellyCreative.AManaOdyssey`.

On the supported pair, check both logs for “Native ColonyTogether spell orders and visuals enabled”. A failed installation removes this integration’s Harmony hooks and requires a restart. To roll back, restore the previous matching folder on every seat before restarting.

## Validation and limitations

Root probes check the optional clock bridge against installed CT. That bridge uses reflection because v11 does not directly expose per-colony OwnClocks ticks; it does not replace the official ManaOdysseyMultiplayer add-on for Spellforge/Council/windows. Verify mana regeneration and cooldowns across colonies running at different speeds, reconnect and load.

With RW_GAME and RW_WS set, run `dotnet run --project MPCompat_ManaOdysseyOwnClocks/tests/Probe.csproj -c Release` to exercise the installed handlers with simulated transport. The probe checks Mana Shield and Pall of Smog orders, effect delivery to a guest renderer, aura timing and held-spell state. It skips texture loading and GPU drawing. The Sproutling fixture also runs the real guest and host handlers, schedules a manual cast and invokes its release callback. It checks that both feeding and healing reach the selected ally once. It uses simplified spell steps without textures and intercepts the effects before they change pawn stats. Run again with `-- --refuse-visuals` or `-- --refuse-summons` to check each registration failure separately.

For a live check, disable auto-cast on a Sproutling, select an injured, hungry ally within sight and order Healing Sap as a guest. After the circle and sap drop, confirm food and injury changes on the server and guest, one cooldown and no second cast. Re-enable auto-cast and verify the host setting. Compare with a normal mage cast and repeat after reconnecting.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
