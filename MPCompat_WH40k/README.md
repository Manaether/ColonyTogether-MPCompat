# [AE-MPCompat] - MIM - WH40k Core

**Target:** [MIM - WH40k Core](https://steamcommunity.com/sharedfiles/filedetails/?id=3092884094).
**Package:** `mpcompat.wh40k`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Scope:** partial (see [compat.json](compat.json)).

## Fixes

- Fix headless server pause/freeze around Assault Pod drop targeting and bind remote target choices to a host-issued ticket for the current drop.
- Relay in-game pod drops, aircraft hop/world-launch and native ground/in-flight mission actions; synchronize vehicle crew boarding/unboarding, seats and gunner assignments through host validation.
- Synchronize native bill configurator, apparel/body paint selection and logistics requisitions using `ControlRefusal` and `ColonyScope`; open appropriate UI locally and mark client-only visual/cache state local.

- Isolate logistics requisition cooldowns by persistent ColonyTogether ownership group in separate-colony sessions. The requester group (not the requesting player or map) owns the exact native catalogue/item/stuff deadline. Only successful host-side native requisitions reach the cooldown write; stale/malformed guest requests cannot execute native drops locally. Existing native eligibility, cost and drop logic is preserved.
- Use ColonyTogether world ticks for the group-wide cooldown so switching between maps on independent clocks cannot change its deadline. New cooldowns are saved/replicated separately using an explicitly host-authoritative field; local lock and replication bookkeeping are excluded. They never update the global dictionary. Shared-colony multiplayer and single-player retain the native cooldown behavior.

A rejected requisition registration leaves the relay inactive. In a separate-colony session, a failed scoped cooldown installation also blocks requests to prevent falling back to one global timer. Check both requisition flags in the startup log. An explicitly shared session can still use native deadlines with an active relay.

## Upgrading existing requisition saves

MIM saves a deadline for each catalogue/item/stuff key without the original map or owner. The module copies those entries before MIM's normal load-time cleanup, which can discard an active map deadline when the world clock is ahead. MIM keeps control of its own dictionary in solo and shared-colony play.

In separate-colony play the host converts the snapshot once, on the first simulation tick, requisition check or save. A single home clock, or several clocks showing the same tick, preserves the remaining duration exactly. For example, a deadline of 200 on a home at 77 becomes 1323 when the world is at 1200. Without independent clocks the original deadline already uses world time.

When home clocks disagree, the original clock cannot be recovered. The host uses the longest remaining wait among current player homes, capped at one configured cooldown for known catalogue entries. This can extend a wait or temporarily restore one that expired on a faster map. A removed home or a changed catalogue may also affect the estimate. Until CT synchronizes the world and provides all required home clocks, the host defers conversion and keeps a separate copy of the original deadlines across saves. Guests wait for the host snapshot. Missing ownership rules also block requests, even for an already-known pawn. A defensive early-save test with missing rules preserves the pre-prune snapshot. This ordering has only been simulated.

The inherited deadline applies to every group until that group's first successful scoped request supersedes it. A saved migration marker, including for an empty snapshot, prevents reimport after expiry, map changes or reload. Later solo/shared requests stay native and are not imported again. The host replicates deadlines and the marker together. ColonyTogether’s `WorldNow` reads the host world tick or the guest’s world-clock row.

## Installation

Copy `MPCompat_WH40k` to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `emitbreaker.MIM.WH40k.Core`, `emitbreaker.MIM.WH40k.AM.Core`.

## Validation and limitations

Shared offline probes verify selected installed MIM/CT signatures, target contract, pause-site rewrite, body/station paint contracts and caravan arrival case. Aircraft and pod-target expiry still need an actual multiplayer test using matching builds. The requisition cooldown is scoped; logistics rating/advancement, influence and other global systems are not changed. Not complete isolation for global Logistics, Subtlety, ChapterDebts, BlackShip, UnitPresets, CultLeadership or faction-specific MatrixTransport/CultBroodStatus/ChoosePath dialogs; custom marking selection remains out of scope.

Dedicated cooldown harness: `dotnet run --project MPCompat_WH40k/tests/Probe.csproj -c Release -p:RimWorldDir="<RimWorld>" -p:HarmonyDll="<Harmony dll>"` (set RW_WS to Workshop app 294100 content directory). 63 isolated checks cover installed MIM IL rewrites and pruning hook, CT clock bindings, both ownership modes, host-only writes, divergent and missing home clocks, expiry, publication retry, and Verse Scribe round-trips with populated, deferred and empty migrations. Ownership and clock values are simulated. No game launched. Live test: order one catalogue item as guest; another pawn of that ownership group must share the timer, a separate group must still be able to request it. Reconnect and reload host save; confirm independent deadlines and expiry, including two maps at different speeds, denied foreign requests, and exactly one supply drop/currency charge per successful request. Verify the same behaviour from host and guest.

Shared offline harness: `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
