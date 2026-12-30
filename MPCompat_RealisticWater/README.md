# [AE-MPCompat] - Realistic Water

**Target:** [Realistic Water](https://steamcommunity.com/sharedfiles/filedetails/?id=3836456822).
**Package:** `mpcompat.realisticwater`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Mark the river map component's visual/render/build cache and `ActiveHostMap` local so server replication does not overwrite client textures.
- Rebuild local water state on replica load; bounded recovery for missing or incorrect-size field, cell, bed and river/flood flow textures. Do not retry endlessly, and wait until initial painting; flow texture can be absent outside rivers/floods.
- Forward client terrain changes to `dirtyCells`; keep `Unblend` host-only.

## Installation

Copy `MPCompat_RealisticWater` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `HoloceneHorror.RealisticRivers`.

## Validation and limitations

Offline shared texture probes cover placeholder validity, first paint, queued rebuild, cooldown and bounded retry. Run the root probe with `-- --water` for texture cases. Real river shading, map switching, altered terrain and flood transitions/reconnect need live visual comparison; no claim of full visual fidelity.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
