# [MPCompat] Progression Robotics — Research Quest Ownership

**Status:** experimental. RimWorld 1.7, ColonyTogether 0.63/API v11, Progression: Robotics effective 1.6 assembly (Workshop 3736402055).

## Fixes

- Native Robotics research completion uses researcher.Map or a random player home map, then queues a preconstructed delayed incident. That overload bypasses CT's native progression owned-incident Add(IncidentDef, int, IncidentParms, int) shim.
- Replace only Robotics' exact research-completion Harmony postfix, and only with separate research enabled. Shared research and single-player use the original postfix.
- On the authoritative host identify the research owner by exact manager identity in the CT bank; during CT baseline admission accept its actual pushed colony context. Reject ambiguous managers, unproven ownership and mismatching researcher faction rather than using a random map.
- Record a durable host-declared pending event per faction ID and research project; choose the researcher's loaded owned settlement when valid, otherwise a stable loaded settlement from the same owner's CT registry. If none exists, defer instead of leaking to another colony.
- On the host game tick enter CT's native per-colony storyteller incident scope, assign the native persisted faction tag, retain the original quest and forced flag, and queue on the map's clock. Mark only once; repeated research callbacks do not duplicate the incident.
- Keep the existing XML-only MPCompat_ProgressionRobotics missing-tag fix unchanged and separate.

## Install

Copy this directory into RimWorld\Mods on every player and load after Harmony, ColonyTogether, Progression: Robotics and the optional XML-only missing spacer tag module. Match builds. No original Workshop file modified.

## Validation / limitations

Build with installed 1.7 managed game directory and Harmony. `tests/Probe.csproj` uses that directory plus RW_GAME and RW_WS environment variables. 15 isolated checks passed. Test real CT scope/tag/clock signatures, replacement Harmony hook, exact manager mapping, deterministic map selection, idempotent project/faction records, and native Verse Scribe including the CT incident owner.

No live host/guest test. Verify research with and without a researcher, shared map and separate map, independent clocks, save/reload before delivery, and guest quest ownership exactly once. Existing already-queued legacy incidents cannot be retroactively attributed; pending records created by this module persist. A completed project that is subsequently reset under the same CT faction ID will not automatically receive its quest a second time. No gameplay or client letter is fabricated if no exact owner/map is known.
