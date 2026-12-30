# [AE-MPCompat] - Progression: Robotics - Research Tags

**Target:** [Progression: Robotics](https://steamcommunity.com/sharedfiles/filedetails/?id=3736402055).
**Package:** `mpcompat.progressionrobotics`
**Platform:** RimWorld 1.7; XML-only definition fix. No Harmony or multiplayer API required by the patch.
**Scope:** fix (see [compat.json](compat.json)).

## Fixes

- Conditionally add a `ResearchProjectTagDef` named `FernySpacerStart` only if no definition exists.
- Preserve the existing reference used by the Mechanitor faction without granting any research or replacing a future definition.
- XML-only patch, no compiled code or multiplayer API requirement.

## Installation

Copy `MPCompat_ProgressionRobotics` to RimWorld\Mods on the host and every client, using matching builds. Load after the listed Biotech and target progression modules when installed: `Ludeon.RimWorld.Biotech`, `ferny.progressionrobotics2`, `ferny.progressiongravship`.

## Validation and limitations

Inspect the conditional patch in `Patches/`. The pack owner reported that the startup errors disappeared after applying the fixes; this is a startup definition repair, not comprehensive Robotics compatibility. Recheck a clean startup after updates and verify Mechanitor scenario research/initial resources. Further multiplayer test required.

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
