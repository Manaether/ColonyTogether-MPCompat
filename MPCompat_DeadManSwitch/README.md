# [AE-MPCompat] - The Dead Man's Switch

Compatibility add-on for [The Dead Man's Switch](https://steamcommunity.com/sharedfiles/filedetails/?id=3819799478). Package ID: `mpcompat.deadmanswitch`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `AOBA.Framework`, `Aoba.Exosuit.Framework`, `Aoba.DeadManSwitch.Core`, `Aoba.DeadManSwitch.Expedition`, `Aoba.DeadManSwitch.AncientCorps`, `Cephalopod.DeadManSwitch.Synthriada`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Fortified mech and building paint scans skip factionless targets. Right-click menus and automatic work scans still consider later player-owned targets with active paint requests. A successful startup reports `paintMech=True` and `paintBuilding=True`.

- Bridges supported RWMT `[SyncMethod]` actions in the Exosuit and Fortified integration to ColonyTogether API v11 without depending on Zetrith's multiplayer API.
- Relays in-game Lifter departures and arrival scenarios, Lifter/Shuttle reward permits and their host-side placement validation, supply requests, selectable raid-group menus, quest decisions, and Occultech renunciation with confirmed project and eligibility checks.
- Relays supported Exosuit drone configuration, ejector/maintenance bay interactions, Fortified cosmetic paint, selected equipment commands and its supported royal permit interactions through the host.
- Keeps presentation-only DMS music and Fortified visual effects local. Repairs faction context in selected DMS gestation, supply pod, weapon-case and dormancy paths, and selected Expedition/Gravship, crater and Ancient Corps interactions so the proper colony is used.

- Deviant extradition RPC v2 resolves the actual ColonyTogether quest owner and checks `ColonyQuests.ForPlayer` for the authenticated requester before deciding. It requires the native owner scope in separated-colony play, rather than using the host faction when the quest pawn is away or in custody. Native timeout resolution is unchanged.

## Verification and limitations

Partial coverage. `tests/Gameplay.cs` checks installed permission/target validators, native method bindings and RWMT bridge classification; `tests/Program.cs` checks Lifter arrival-mode roundtrips and required/optional targets. These offline checks do not prove every relay operates correctly in multiplayer. Custom Fortified planning dialogs beyond native ColonyTogether coverage, the ammo-selector closure, global Ancient Corps LastPilot check and huntdown timer separation remain unresolved. Test Lifter transport, permits, quests and interactions with the relevant optional mods on both host and guest, including an unauthorized target, a save/reload and late join.


The Occultech sanction and Deviant Legacy progression remain unfinished per-colony integrations. The DMS components store a game-global sanctioned project list, permanent hostility, collateral factions, pending grants, court refresh, capture timers and revival watch. These are coupled to Fortified's global huntdown definitions and FleetTrackingUtility, including SuspendAll/ResumeAllNow and one bound hunt pawn. Swapping the DMS component fields alone would still affect other colonies' hunts and relations. A separate coordinated migration needs ownership-keyed state, native hunt scheduler integration, explicit migration of old saves and two simultaneous active hunts as a regression fixture. The new [Synthriada Gene Farm module](../MPCompat_SynthriadaGeneFarm/README.md) is separately experimental; it does not split this global state.

Test two different owners with active extradition quests; guest A can decide only A's quest, guest B's is unchanged, and an unresolved native quest owner must be refused in separated mode. Reconnect and verify the quest remains resolved exactly once. Native timeout must still resolve on host.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
