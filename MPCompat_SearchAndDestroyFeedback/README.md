# [AE-MPCompat] - Search and Destroy (Continued)

Pending toggle feedback belongs to the current guest and colony. Switching colonies in the same slot, disconnecting or becoming a spectator clears the temporary display. The authoritative pawn setting stays with the pawn.

**Target:** [Search and Destroy (Continued)](https://steamcommunity.com/sharedfiles/filedetails/?id=3232242247).
**Package:** `mpcompat.searchanddestroy.feedback`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Replace cached melee/ranged toggle getter reads with the current `ExtendedDataStorage` world-component record by pawn ID in multiplayer; missing record stays false without insertion.
- Refresh stale captured data before the original native host toggle; it still performs its own state change and job interruption once. Coalesce and publish the native world component via API `SendNow` on host update.
- Optionally supplement native `OrderEcho` with bounded per-pawn display-only echo for controllable single selection; keep native group/multi-selection, rollback on failure and clear on expiry/session changes.

## Installation

Copy `MPCompat_SearchAndDestroyFeedback` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `memegoddess.searchanddestroy`.

## Validation and limitations

The dedicated probe reproduces stale native getter after replacing a record; checks corrected lookup, unchanged native host toggle, coalesced publication, no client publication, bounded echo and installed API binding. See `AUDIT.md`. Actual host/guest, grouped selection, Spellbook, paused host and reconnect are still required. No extra gameplay orders or custom RPC.

Dedicated offline regression: `dotnet run --project MPCompat_SearchAndDestroyFeedback/tests/Probe.csproj -c Release` (from the repository root; set RW_GAME/RW_WS for your Steam library as needed).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
