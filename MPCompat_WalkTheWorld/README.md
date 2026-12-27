# [MPCompat] Walk the World — dedicated-server edge travel

Experimental for RimWorld 1.7, ColonyTogether 0.63/API v11 and the installed Walk the World 1.6 fallback (Workshop 3546716725). The original mod declares 1.6. Test on a new disposable world before considering campaign use.

## Why a guest can miss the departure

The exact cause of the reported missed departure remains unconfirmed. The original component samples the selected pawns during a simulation tick. CT runs that tick on the authority, while the guest owns a separate selection even on the same computer. The bridge watches the local play screen, suppresses the native edge departure in MP and sends a request only after confirmation. Solo retains the original behavior. The normal guard targets GameComponentTick. If legacy Unity settings prevent reading its instructions, the guard intercepts GetLeavingPawn instead.

## Allied visits in 0.3.0

Upgrade the server and all guests together for action v3. From your home or exploration camp, walk toward an adjacent loaded allied settlement and choose **Visit allied colony**. The host checks both colony identities, the settlement, alliance, hostility and entry cooldown again before departure. A visit grants no control over residents.

After arriving by caravan or on foot, select only your own drafted colonists. Move inland first, then walk to the edge toward free land or your own loaded home or camp. You can leave a registered settlement after a peaceful end to an alliance. For other departures use the native caravan command. If ColonyTogether delays arrival, check the caravan on the world map before issuing another order.

## Using the experimental build

With RimWorld and the dedicated server stopped, use matching copies of this complete folder on all seats after Harmony, ColonyTogether and Walk the World. Keep the upstream files unchanged. Verify the startup line containing “Host-validated edge travel enabled” on both sides.

1. Select one to eight drafted, controllable colonists. Move all of them onto the outermost cells of the same map, facing the same compass sector from the center. Do not carry another pawn or a hauled object.
2. Keep the group selected. Confirm the destination in the local window. This MP confirmation is intentional even if the original preview is disabled. Everyone and AlwaysAsk do not expand the party.
3. Wait for the host response. The requesting client looks for the replicated map and party before selecting a colonist. Other players keep their view. To prompt again after cancelling or a refusal, move the party off the edge and back. If a reply times out, check the host's actual pawn locations before trying again.

## NPC raids and trade visits

Walk to the edge of an owned home or exploration camp next to a single NPC settlement without a loaded map. The local window shows the settlement and faction.

- **Trade** requires a non-hostile trading partner and an eligible negotiator. The host forms one stationary caravan on the adjacent tile. Once its ID and all party members match on the guest, use the normal caravan **Trade** command. The bridge never creates a second trader or directly exchanges inventory. Continue travelling on the world map as a caravan.
- **Attack** requires a second confirmation. Attacking a non-hostile faction carries diplomatic consequences. The host uses RimWorld's synchronous `SettlementUtility.AttackNow` inside the requesting colony's scope so generation, diplomacy and drafted entry stay together. This private method is version-sensitive. Native raid generation and edge placement can be slow and use different rules from an exploration camp.
- **Bring back loot** with the normal **Reform caravan** command after victory. An edge retreat from an NPC map or its ruins only moves the selected party with its inventory to supported adjacent land or the group's loaded map. It cannot collect loose loot. Another player faction present on the map blocks this retreat.
- A changed target, changed hostility, unavailable action, occupied tile or player settlement cannot silently turn into another action. A failure during or after caravan formation needs a host check of the world map and pawn locations before any retry.

## Scope and safeguards

- The request contains the origin map, proposed adjacent tile, distinct pawn IDs, action, settlement ID and faction ID. The server resolves the authenticated sender and live pawns. A disconnected player, spectator, unknown owner, foreign pawn, permission veto, invalid terrain or changed heading prevents departure. The server rechecks before departure. CT ownership lookups depend on the 0.63 internal API.
- Exploration normally starts from an owned home or owned exploration camp. It supports free surface land and return to an already loaded home or exploration camp of the same group. Extra world objects, unsupported foreign maps, new landmarks, non-surface maps, quest sites and player settlement attacks are outside this bridge.
- On empty land the host creates the native ExplorationTile parent with the travelling faction before generation. The original size setting is limited to 30–200, default 60. Each party member gets a distinct standable arrival cell near the mirrored edge before anyone exits. Native caravan exit and entry handle pawn movement. The bridge does not copy weather, spawn traders or run WTW's random incident routine.
- This module covers edge travel only. Avoid the separate upstream world caravan Walk Tile and abandon commands in MP until independently verified. Existing game and mod map removal behavior still applies.
- A map can already exist when a later validation fails. A mod exception after caravan formation or spawning can leave a partial transfer. There is no automatic retry or guaranteed rollback. Stop on a discrepancy and return to the disposable pre-test save. Do not remove the original mod from a save containing its world objects.

## Verification

Run `dotnet run --project MPCompat_WalkTheWorld/tests/Probe.csproj -c Release` from the repository root with RW_GAME and RW_WS set. The probe installs Harmony hooks on the installed assemblies, checks the CT wire codec, and exercises the request handler with simulated ownership, permissions, route, generation, settlement availability, negotiation, raid and transfer operations. The 0.3.0 probe passed 73 isolated checks, including tests against the installed CT alliance and map ownership methods. It does not open a window, generate a real map, transfer loot or complete a trade over the network. See the [dedicated guest checklist](../THREE-COLONIES-TESTS.md#experimental-edge-relay) for the remaining network tests.
