# [AE-MPCompat] - Walk the World

In 0.6.4 travel prompts and pending camera follow belong to the game, player and settlement group that issued the request. Switching colonies cancels local follow. It leaves an accepted host transfer alone. Test by switching while another controller watches the arrival.

Experimental for RimWorld 1.7, ColonyTogether 0.64 (host API v12, client library v11) and the installed Walk the World 1.6 fallback (Workshop 3546716725). The original mod declares 1.6. Test on a new disposable world before considering campaign use.

## Vehicle routes in 0.6.3

The host now refreshes cached vehicle movement costs before rebuilding regions for an ordinary edge return or a direct crossing. Previously a live inland region could hide stale costs between the edge and home. The refresh shares the existing 30-second cooldown for that region updater. Newly initialized grids retain the empty-grid fallback. A separate failed-order retry remains available immediately after arrival. Host logs include the source and requested destination or a rate-limited reason a retry was skipped. Vehicle Framework still checks the entire vehicle footprint and reachability, and Multiplayer validates the order.

On a test save, return by caravan and then by direct crossing to a map with existing vehicle regions. Try a short drive and a long drive to an open garage, then an unreachable enclosed destination. Check the host log and confirm a real obstruction still blocks the order. The exact cause of the reported long-distance refusal needs live verification.

## Vehicle departure messages in 0.6.2

An overloaded VIF cabin now reports excess cargo separately from driver, passenger and fuel problems. The weight check includes loose items on the cabin floor. Move items outside to reduce the load. With Vehicle Interior Framework compatibility 0.5.0, use the parked vehicle's **Contents** tab to unload. A separate refusal identifies impassable world terrain. These messages do not relax any host checks.

## Vehicle landings in 0.6.1

A vehicle walking into a camp or returning home tries the original 14-cell search first. When that fails, the host considers additional positions along the arrival edge, nearest first. On a 60×60 camp it can search the whole approach up to the middle of the map. On larger maps the fallback is limited to 60 cells sideways and 30 rows inwards. It checks the original and rotated footprints, vehicle claims, terrain, occupants, fire, items, spawn damage and the route inland before departure. A clear but isolated pocket still fails.

If Vehicle Framework supplies no usable inland region, the host can refresh path costs and regions once under the existing worker lock and cooldown. A distinct message identifies missing routes. A failed search leaves the vehicle and its contents on the original map. The server log records the destination size, direction and whether an inland route was available. Regular caravan spawns keep their local search.

## Quest sites in 0.6.0

Update the server and all guests together for edge action v4. Walk to the edge of a home or exploration map facing a single adjacent quest marker. The prompt names the site. Choose **Enter site** to arrive by caravan. A site that can affect faction relations requires **Attack** and a second confirmation. A factionless objective needs only the normal confirmation.

The host checks the route, party, site identity, faction, quest access, cooldown and map state again. Riders bring their mounts. A single crewed land vehicle travels through Vehicle Framework's caravan entry. The game handles site generation, threat letters, diplomacy and quest effects through its native arrival code. Loaded sites use normal map entry if the clock allows immediate arrival and no other player faction is present.

For a return trip, move inland before walking back out. Reform a caravan to pack loot or bring unselected pawns. Leaving the last pawn can end a site under normal quest rules. If the site changes after departure, check for the caravan on the world map before giving another order.

This covers standard RimWorld Site markers, including modded objectives that use that same arrival type. Peace talks, escape ships, custom world object types and destinations with overlapping objects still need their own caravan interactions. **Walk This Tile** on an existing caravan remains an exploration command.

Live verification is pending. On a disposable world, test a guest entering a factionless quest, an attack with a warning and a loaded objective. Verify quest progress, letters, mounts, crew, cargo, exit and reconnect on both clients. Try another colony's private objective and a site that expires during confirmation.

## Vehicle routes in 0.5.1

The multiplayer host refreshes Vehicle Framework regions on the destination map for direct crossings and ordinary land caravans returning by the edge to their own colony. The host checks the final rotated footprint against live vehicle regions. It prefers regions reaching the inland Home area. Where the map has no drivable Home area it uses the largest connected interior instead.

- **Walk the World** checks the route before leaving. With no clear, connected landing nearby, the vehicle stays on the source map.
- **Form Caravan** keeps Vehicle Framework in charge of the caravan. After the native search and clamp, the host checks each land vehicle and looks up to 14 cells away for a safe landing. If none exists, the original spawn is preserved so a partially unloaded caravan is never discarded. Custom arrival validators, centre spawns, boats and arrivals in another faction’s territory keep their native placement.
- **Go here** requests that reach the host get one more Vehicle Framework lookup after a refused single-vehicle destination search. The host recalculates costs for the vehicle and its region owner, rebuilds their shared regions and clears the reachability cache. It never submits an order itself. Vehicle Framework and ColonyTogether can still reject the move. A disabled menu on the guest that sends no order cannot trigger this retry.

Arrival and failed-move refreshes each have a 30-second cooldown per shared grid. The first refusal after arrival can trigger a deeper refresh immediately. The host log records the result under `[MPCompat_WalkTheWorld] Refreshed vehicle routes`. A refresh scans a map and may take time on large colonies.

**Live test pending.** On a disposable world, bring a Mule home by normal caravan, then repeat by walking. As a guest, drive from the edge toward an open spot near the garage. Confirm crew, cargo and movement on both seats. Repeat with a walled-off destination and verify it remains inaccessible. Check that repeated orders do not cause repeated rebuilds. Do not remove any saved world objects for this test.

## Vehicle crossing in 0.5.0

Select one drafted, driveable Vehicle Framework land vehicle. Board the driver and any passengers first. Drive until any part of the vehicle reaches the outer three cells of the map, then confirm the walk. After cancelling, move the entire vehicle clear of that strip to rearm the prompt. Foot parties and riders still use the outermost cell.

The host checks control of the vehicle and each occupant, seat continuity, fuel where required, and terrain on both world tiles. The vehicle crosses as a single unit with its boarded crew and loaded inventory. Complete loading before departure because Vehicle Framework clears pending loading orders on despawn. The host checks the whole landing area, including Vehicle Framework’s rotation offsets, before departure. The vehicle arrives facing inland and outside the trigger strip.

This route supports empty land and the colony’s own loaded home or camp with immediate entry. Use a caravan for mixed groups, multiple vehicles, settlement interactions or delayed entry. The maximum is eight occupants from the same colony. The bridge uses Vehicle Framework directly. Leave the separate vehicle travel addon disabled during testing.

On a disposable world, cross each edge as a guest with a VVE Mule, driver, passenger and a counted stack of cargo. Verify one arrival, control, both seats, stack count and camera on the guest. Check the host and reconnect. Try a blocked landing and a foreign driver and verify that neither can leave.

## Camera follow in 0.4.1

When an empty camp disappears, RimWorld can open the planet view while the new map loads. The requesting client now keeps following the party through that transition. Once every expected pawn appears on the destination map, the camera centres on a human traveller if available and selects them. If a loading event delays the camera switch, the client can retry the camera within the existing arrival timeout. It sends the travel order only once.

You can still switch away from a loaded map or select something else to cancel the follow. **Walk This Tile** also respects leaving a destination that appears before the server reply. The camera change is local to the player who ordered travel. No new network action or save conversion is required.

For a live check, leave a temporary camp with its last drafted pawn and let the camp disappear. Confirm the traveller is selected after generation and that another faction's camera stays put. Repeat with **Walk This Tile** and with a deliberate change of selection while waiting.

## Multiplayer review and changes in 0.4.0

Install the same build on the server and every client. The caravan button uses a separate WalkTile v1 action.

| Area | Behavior in multiplayer | Remaining checks |
| --- | --- | --- |
| Walk This Tile | The click records the caravan, current tile and sorted membership. The host verifies them before and after generation and creates an owned exploration camp. Enter on empty passable surface land or in your own loaded exploration camp. | Verify the button on a moving caravan and compare the tile and inventory on both screens. |
| Existing maps | Walk out of an older neutral exploration camp without assigning it to anyone. Foreign, overlapping and unrecognized maps remain protected. | Reload an older camp, then leave on foot and mounted. |
| Caravan members | The complete caravan must belong to and be controllable by the requesting colony. The CT action codec accepts up to 128 members. Use normal caravan commands for mixed factions, prisoners, settlement visits and quest sites. | Compare animals, gear, food and stack counts before and after crossing. |
| Giddy-Up | Direct edge crossings preserve current riding pairs. During immediate caravan entry, Giddy-Up can only remount a reserved animal that arrived with this party. | Check both riders on a guest, including an old reservation left at home. |
| Map removal | WTW keeps its confirmation. Only an owned, empty camp can be abandoned. Returning player pawns or a change of ownership cancel pending removal. Normal automatic cleanup of empty untouched camps remains native. | Test on a disposable camp. Reconnect after removal and check maps and world objects on both clients. |
| Clocks | A frozen map without an incoming player or a stopped map with paced entry blocks the transfer. A paced allied visit needs normal caravan travel because the delayed native arrival cannot recheck the alliance. | Check immediate, waiting and stopped clocks separately. CT can still defer a raid or a return in a native caravan. Verify its path before another order. Delayed native entry may require manual remounting. |
| Replies and camera | An uncertain reply starts a bounded search for the full selected party on the expected tile. The client never resends the order automatically. Leaving a loaded map or making a new unrelated selection cancels camera follow. | Test a slow raid, an interrupted reply and a player changing maps while waiting. |

**Boundaries.** The caravan command no longer uses the upstream generator that copies the active screen's weather and can roll extra events or create a settlement trader. Use vanilla caravan interactions for occupied destinations. The patch excludes new landmark maps. It does not change Odyssey mutator cleanup on existing landmarks, WTW's NPC quest menu, trader inventory overrides, settlement jobs or combat behavior. Trade windows, item transfer, raid loot and live map replication still require a dedicated client test.

**First live check.** On a disposable world, send a guest caravan with two riders to an empty surface tile. Press **Walk This Tile**. Confirm that only this guest follows the new map, move inland, then cross an edge together. Check the original riders, mounts and inventory on both clients. Reconnect and verify that the empty origin was removed once. Repeat with a second colony remaining at the origin and confirm its pawns and map remain present.

## Leaving an older Walk This Tile map

If an older **Walk This Tile** map has no colony owner, select your drafted colonists. Move one cell inland if already on the edge, then approach the edge facing adjacent empty land or your own loaded home or camp. Confirm the walk. The host can recognize the original neutral exploration map even if it was created before this update.

Walking out leaves that older map unclaimed. This exception only allows an ordinary walk from a loaded, factionless Walk the World exploration camp with no ColonyTogether site record. It grants no new settlement actions or destination access. For the live check, try a guest caravan with two mounted colonists and verify both riders and animals on the destination map.

## Mounted travel in 0.3.1

Select the drafted riders at the map edge as usual. With [Giddy-Up 2 Continued](https://steamcommunity.com/sharedfiles/filedetails/?id=3674332861) active, the host adds the animal each colonist is riding. A previously reserved animal stays behind. The limit of eight applies to the selected colonists. Each can bring one current mount.

The host checks the riding relationship, position, faction, health, control permissions and ownership before departure. A changed pair or an unsafe mount cancels the group transfer. During direct entry, the bridge asks Giddy-Up to remount the same pairs once everyone has spawned. A trade caravan stays on the world map with its animals. If ColonyTogether holds a caravan at a frozen destination, check the world map before issuing another command.

For the live check, cross with one mounted guest and a second rider, then return. Confirm both players see the original animals and can keep riding. Repeat after dismounting one rider and verify the reserved animal stays home. This update leaves completed trips and existing saves untouched.

## Why a guest can miss the departure

The exact cause of the reported missed departure remains unconfirmed. The original component samples the selected pawns during a simulation tick. CT runs that tick on the authority, while the guest owns a separate selection even on the same computer. The bridge watches the local play screen, suppresses the native edge departure in MP and sends a request only after confirmation. Solo retains the original behavior. The normal guard targets GameComponentTick. If legacy Unity settings prevent reading its instructions, the guard intercepts GetLeavingPawn instead.

## Allied visits in 0.3.0

Upgrade the server and all guests together for action v4. From your home or exploration camp, walk toward an adjacent loaded allied settlement and choose **Visit allied colony**. The host checks both colony identities, the settlement, alliance, hostility and entry cooldown again before departure. A visit grants no control over residents.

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

- The request contains the origin map, proposed adjacent tile, distinct pawn IDs, action, settlement ID and faction ID. The server resolves the authenticated sender and live pawns. A disconnected player, spectator, unknown owner, foreign pawn, permission veto, invalid terrain or changed heading prevents departure. The server rechecks before departure. CT ownership lookups use internal methods checked against 0.64.
- Exploration normally starts from an owned home or owned exploration camp. It supports free surface land and return to an already loaded home or exploration camp of the same group. Extra world objects, unsupported foreign maps, new landmarks, non-surface maps and player settlement attacks are outside this bridge.
- On empty land the host creates the native ExplorationTile parent with the travelling faction before generation. The original size setting is limited to 30–200, default 60. Each party member gets a distinct standable arrival cell near the mirrored edge before anyone exits. Native caravan exit and entry handle pawn movement. The bridge does not copy weather, spawn traders or run WTW's random incident routine.
- Caravan exploration and edge travel use separate host checks. The upstream simulation and buttons retain their original behavior outside multiplayer.
- A map can already exist when a later validation fails. A mod exception after caravan formation or spawning can leave a partial transfer. There is no automatic retry or guaranteed rollback. Stop on a discrepancy and return to the disposable pre-test save. Do not remove the original mod from a save containing its world objects.

## Verification

Run `dotnet run --project MPCompat_WalkTheWorld/tests/Probe.csproj -c Release` from the repository root with RW_GAME and RW_WS set. The probe installs Harmony hooks on the installed assemblies, checks the CT wire codec, and exercises the request handler with simulated ownership, permissions, route, generation, settlement availability, negotiation, raid and transfer operations. The 0.6.1 probe covers departures from a 60×60 camp towards both 60×60 and 250×250 maps, all four entry edges, disconnected landings, stale vehicle grids and blocked arrivals. The site checks simulate native arrival effects and CT quest access. The host simulations use real VF footprint and seat types with simulated map, pathing, world exit and spawn operations. The native caravan and order tests load real VF data types and inspect the patched calls. They simulate region rebuilding, path costs, the destination lookup and spawning. Use `--without-vehicles` to omit Vehicle Framework. The probe exercises the original button delegate without rendering the legacy Unity iterator. Pass `-- --without-giddy` to exercise the optional dependency fallback. It does not open a window, generate a real map, transfer loot or complete a trade over the network. See the [dedicated guest checklist](../THREE-COLONIES-TESTS.md#experimental-edge-relay) for the remaining network tests.
