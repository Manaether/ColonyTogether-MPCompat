# [MPCompat] Tech Advancing — Colony Research Levels

**Status:** experimental. RimWorld 1.7, ColonyTogether 0.63/API v11, installed Tech Advancing 1.7. Optional Progression: Gravship 1.6 fallback and Vanilla Gravship Expanded.

## Fixes

- **1.0.1** keeps the first occurrence of each of two Tech Advancing information messages per multiplayer game on the server and clients. The messages are "Loading finished." and "Flushing old Research Manager values." They are emitted during world component serialization, including saves. The filter only hooks the Tech Advancing logger. Startup without a game, single player, other information messages, warnings, errors and the original save and reset operations remain unchanged.

- ColonyTogether creates additional player factions pointing at the *same* FactionDef. The native Tech Advancing writes to that shared def and keeps static per-process research counts. A guest promotion can therefore affect the host's reads; the bundled TechAdvancingMultiplayer compatibility serializes one host faction definition.
- Replace only TA's exact research-reapply postfix while separate research is active; prevent direct TA recalculation from mutating that shared field. In single-player/shared-research mode the native path is retained.
- Read each actual CT research bank (primary or exactly matching faction-ID manager) on the host's coordinator tick, never its temporary fallback to the primary manager for an unadmitted guest. Derive the independent level using the owner's actual completed projects, baseline scenario type and TA rule configuration (strict percentage, first incomplete era, excluded tags/tabs/techprints, optional high-tech colonist condition).
- Store each colony's effective level, original baseline and rule outcomes in a game component, serialize via Verse, explicitly declare the dictionary host-owned, and request native CT replication. A missing record defaults to the unmodified starting definition, never another owner's promotion.
- Patch only the precise faction-tech-level loads in ResearchProjectDef.CostApparent, ProgressApparent and ResearchManager.ResearchPerformed; preserve native TA CostFactor behavior.
- Replace Ferny's two specific optional Gravship quest eligibility postfixes with the effective level of the CT-scoped Faction.OfPlayer; preserve native extra conditions and other storyteller patches.
- Public optional API for separately scoped consumers: MPCompat_TechAdvancing.ScopedTech.EffectiveLevel(Faction). With no CT separate research it returns the native FactionDef level; null returns Undefined when available.

## Install

Copy this directory into RimWorld\Mods on the server and every client; load after Harmony, ColonyTogether, Tech Advancing, and optional Progression: Gravship. This does not replace the original mods. Use matching builds. The project includes the existing v11 API facade, as do the other MPCompat modules.

## Validation

Follow the [shared build steps](../README.md#run-the-checks). The probe expects `RW_GAME/Mods/TechAdvancing_735268789/1.7/Assemblies/TechAdvancing.dll` and loads `RW_WS/3522893553/1.6/Assemblies/ProgressionGravship.dll`. The latter is optional for gameplay and required by this test.

From the repository root, run `dotnet run --project MPCompat_TechAdvancing/tests/Probe.csproj -c Release`. For a Steam subscription without a local copy, use the [Workshop-only test setup](../README.md#workshop-only-test-setup).

44 isolated checks passed, covering installed CT/TA binding signatures, actual Harmony IL rewrites of all three vanilla costs, two factions sharing one def with distinct apparent costs, rules/caps/exclusions, record idempotence and actual Verse Scribe restoration.

The logging probe sends 1,046 pairs through the installed Tech Advancing logger with a simulated multiplayer session. It checks per-game reset, severity filtering, single player and the native FlushCfg side effect. For a live check, compare server and guest logs across several saves and a reconnect. Confirm each exact message appears at most once per active game after entering multiplayer.

The refresh probe uses two actual ResearchManager instances in an installed CT bank with stubbed game and scenario lookups. A shared Industrial faction definition and separate Neolithic and Industrial scenario picks produce costs of 200 and 100 for a project with base cost 100 under the installed TA cost postfix and default settings. Only the guest completes the fixture projects and passes the VGE Gravship gate. A missing scenario pick during refresh previously overwrote the recorded tribal start with Industrial. The host now retains that faction's saved original level until CT supplies a pick again. A new faction without either source still uses the original definition.

## Limitations / required live test

This is **not** global FactionDef isolation. Other vanilla or third-party reads of FactionDef.techLevel are not redirected, and old global def mutations on native load are not removed. TA's static config preview and standalone notification letters are not independently routed in this module. The TA rules remain host-wide settings; per-colony research determines resulting levels. Existing saves without this store derive the levels anew from their actual CT banks. Host computations/replication happen on the next ticks, not optimistically on a client. No cloning faction defs or rewriting saved definitions. If a target/patch signature changes, rollback and retain native compatibility.

First test guest-only research crossing a threshold with two different scenario eras, actual cost and research progress, Gravship quests, late join/save/reconnect and visual integration. Test shared research and single-player preservation. No live multiplayer session was run.
