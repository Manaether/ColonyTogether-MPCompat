# [MPCompat] Spellbook - Shared Pawn Layouts and Gizmos

**Target:** [Spellbook](https://steamcommunity.com/sharedfiles/filedetails/?id=3727983758).
**Package:** `mpcompat.spellbook`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** experimental (see [compat.json](compat.json)).

## Fixes

- Persist group names, membership, group/entry order, collapse state, sorting and stored/hidden entries by pawn ID in a host-side `PawnBookStore`. Same controlled pawn has shared layout; distinct pawns remain isolated even when signatures match.
- Authenticate read/write through `CanControl`, use optimistic revisions to prevent stale writes and restore the host record on conflicts. Keep local replicas out of native preferences serialization; only exact attributable native save/pawn layouts may migrate.
- Scope nested gizmo owner to the actual spawned entry subject via registered v11 provider; restore scope after draw/processing and retain native CT authority. Do not register the entire popup local or execute arbitrary callbacks.

## Spirits self-casts in 1.2.0

When Spirits is active, guests can use Ethereal and Corporeal from Spellbook or the normal pawn buttons. The host resolves the exact granted ability on the same pawn and map. It checks control, visibility, availability and the native self-cast rules before starting the verb. Refusals appear on the requesting client. Other abilities retain their normal routing. Mana Odyssey spell orders are handled separately in [Mana Odyssey OwnClocks](../MPCompat_ManaOdysseyOwnClocks/README.md).

With RW_GAME set, run `dotnet run --project MPCompat_Spellbook/SpiritTests/SpiritProbe.csproj -c Release` for isolated checks. Live guest casting still needs testing.

## Installation

Copy `MPCompat_Spellbook` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `mrk.spellbook`.

## Validation and limitations

Dedicated probe checks installed owner fields and nested scope, native group rename/order/visibility, distinct pawn signatures, revision conflict, real wire codec and Verse save/load. See `AUDIT.md` for the live matrix. Only living spawned controlled pawns are editable; mapless/non-pawn layouts and window settings are untouched. Deferred right-click callbacks, grouped/ambiguous gizmos, targeter and popup lifecycle require live tests. Test same pawn with two controllers, other pawn and reconnect.

Dedicated offline regression: `dotnet run --project MPCompat_Spellbook/tests/Probe.csproj -c Release` (from the repository root; set RW_GAME/RW_WS for your Steam library as needed).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
