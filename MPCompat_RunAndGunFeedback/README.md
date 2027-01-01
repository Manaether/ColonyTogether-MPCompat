# [AE-MPCompat] - RunAndGun - Continued

Pending toggle feedback belongs to the current guest and colony. Switching colonies in the same slot, disconnecting or becoming a spectator clears the temporary display. The authoritative pawn setting stays with the pawn.

**Target:** [RunAndGun - Continued](https://steamcommunity.com/sharedfiles/filedetails/?id=3562365100).
**Package:** `mpcompat.runandgun.feedback`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`) 0.63 and 0.64. This module uses the bundled API v11 bridge.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Hook the official CT RunAndGun request only after verifying the API v11 or v12 call and its existing version 1 action payload (pawn and desired toggle state). Reuse the native host action and its permission checks.
- Track pending display by local game/player/pawn with five-second expiry. Show the expected checkbox and awaiting-server hint only during GUI rendering; restore original values even on exception.
- Wait for acknowledgment and replicated state; roll back rejection/uncertainty/timeout, ignore stale replies and repeat clicks while pending. Other pawns unaffected. Host/SP unchanged.

## Installation

Copy `MPCompat_RunAndGunFeedback` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `memegoddess.runandgun`.

## Validation and limitations

Dedicated probes cover the official RPC and permission contract on CT 0.63 and 0.64, changed payload rejection, the native prefix with simulated transport, independent pawn ledger, rollback, timeout, selection/session reset and rendering restoration. Live guest test still required, including grouped selection and Spellbook. See `AUDIT.md`. Run and Hide has no separate toggle; Search and Destroy has a different native route and separate compatibility module.

Dedicated offline regression: `dotnet run --project MPCompat_RunAndGunFeedback/tests/Probe.csproj -c Release` (from the repository root; set RW_GAME/RW_WS for your Steam library as needed).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
