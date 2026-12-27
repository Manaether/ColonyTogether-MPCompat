# [MPCompat] RunAndGun - Toggle Feedback

**Target:** [RunAndGun - Continued](https://steamcommunity.com/sharedfiles/filedetails/?id=3562365100).
**Package:** `mpcompat.runandgun.feedback`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Hook the official CT RunAndGun request only after verifying the exact v1 RPC and target contract. Reuse its native host validation and single request; do not add a competing action.
- Track pending display by local game/player/pawn with five-second expiry. Show the expected checkbox and awaiting-server hint only during GUI rendering; restore original values even on exception.
- Wait for acknowledgment and replicated state; roll back rejection/uncertainty/timeout, ignore stale replies and repeat clicks while pending. Other pawns unaffected. Host/SP unchanged.

## Installation

Copy `MPCompat_RunAndGunFeedback` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `memegoddess.runandgun`.

## Validation and limitations

Dedicated probe covers installed RPC and permission contract, exact native prefix with simulated transport, independent pawn ledger, rollback, timeout, selection/session reset and rendering restoration. Live guest test still required, including grouped selection and Spellbook. See `AUDIT.md`. Run and Hide has no separate toggle; Search and Destroy has a different native route and separate compatibility module.

Dedicated offline regression: `dotnet run --project MPCompat_RunAndGunFeedback/tests/Probe.csproj -c Release` (from the repository root; set RW_GAME/RW_WS for your Steam library as needed).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
