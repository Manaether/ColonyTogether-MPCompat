# [AE-MPCompat] - Vehicle Interior Framework

Experimental 0.8.0 for RimWorld 1.7 and the recorded Multiplayer 0.64, Vehicle Framework and [Vehicle Interior Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3184281714) builds. Use a disposable copy of the campaign. Live multiplayer testing is pending.

**Keep existing cargo** starts checked for each new multiplayer Form Caravan or Reform Caravan draft with interior cargo available. The choice follows the draft through route selection. VIF counts the selected vehicles’ loose cabin items, shelf contents, vehicle inventory and items carried by people inside or aboard. Crew selection stays separate.

Quantities are **final totals**. If the Mule already has six meals, asking for ten means packing four more. Turning the option off subtracts the six from the draft. Turning it on adds them back up to the row maximum. A row shared by several vehicles shows their combined total. Changing a checkbox moves nothing until you send the caravan. Asking for fewer items than are aboard may unload the excess.

Automatic travel supplies can still choose food, medicine or beds. Turn that setting off to set exact supply totals. Check both options on a backup with a mixed stack, change the route, then confirm the amounts at departure and arrival. Repeat on reform with a second vehicle left behind.

On return, the host now identifies the cabin’s ticking objects by reference. An unrelated stale map index in a shared tick queue can no longer interrupt this transfer. The patch does not replay past clock shifts. Check cabin power and pawn jobs on return and after reloading the backup.

In 0.6.5, when a guest reforms a vehicle caravan, the host now resolves selected cargo from the inventory of selected passengers on the outside map. For example, a monosword in a selected passenger's inventory can satisfy the amount RimWorld selects automatically. The host still checks permissions, item availability and weight, and VIF handles packing.

In 0.6.4 an outside driver can board with a personal weapon or meal without changing a complete cargo order. When packing starts, the host records each outside passenger’s unlisted inventory stacks. These still weigh against the vehicle limit. Moving a stack out of that pawn’s inventory or increasing its size restores normal cargo checks. Existing cabin goods, goods already aboard and reforming caravans keep VIF’s normal counting rules. Older packing jobs have no inventory record. Cancel and form a fresh caravan to use this protection.

## Force departure in 0.8.0

Inspect the vehicle to check packing progress. **Force departure** shows missing and surplus quantities. Back keeps the order active. Confirm asks the host to leave with the goods physically aboard, even if they differ from the order. The order itself stays intact. Ordinary packing still aims for the requested totals.

The host stops this caravan’s item pickups and unloads, including queued jobs and hauls through the cabin door. A hauler carrying goods puts them down nearby on the current map. Goods dropped outside stay behind. Goods dropped inside travel with the vehicle. If placement fails, departure waits and retries. Boarding and carrying passengers can continue.

The host checks colony control, crew, physical cargo and vehicle capacity again before departure. The crew must fill the driving roles and reach a valid exit. Check the vehicle’s inspection text if the caravan waits. The host saves approval with the packing job and reads older force decisions on reload.

### Multiplayer checks on a backup

1. Form a Mule caravan as a guest with an outside driver carrying a personal meal and weapon. Check normal Send and cancel the Force prompt once. Verify packing continues and the driver keeps both items.
2. Request eight items. Force with five aboard during pickup and with ten aboard during unloading. Repeat on reform, with the driver already seated, and during a portal haul. Verify the actual stacks on both maps and on arrival. Check that passengers can board and no item is lost or duplicated.
3. Save during packing, reload and reconnect. Try a second Force request and a request from a different colony. Expect a single departure with no foreign control. Check a missing driver, overweight load and blocked exit separately.

The offline probes run simulated guest commands through host validation and VIF departure to a mocked Vehicle Framework world handoff. Live networking, travel and arrival still need the checks above.

In 0.6.3 **Send** announces packing to the guest only after the host confirms that the job started. If a spare stack becomes unavailable, the host uses the remaining eligible stacks from the same row when they cover the full order. A shortage identifies the affected item. Each selected pawn is required individually, including animals in a group. Unchecked riders leave their cached seats out of the request. The host still checks colony ownership, drivers, seats, capacity, cargo already aboard and the route.

To test on a backup, send a Mule with a driver and a partial supply order. Have another colonist reserve a spare stack while the dialog is open. Check that packing starts once and the requested count is unchanged. Repeat with too few supplies and expect a rejection without a green packing message. Untick a previously assigned passenger, leave the driver assigned and check who departs. Repeat through the travel warning and with a separate colony.

In 0.6.2 **Cabin access** lists pawns directly and groups animals and mechs by species. Species start collapsed. Search reveals matching individuals and clearing it restores the previous view.

For guest caravans with an interior, **Send** checks for missing stack references before Vehicle Framework reads them and again at confirmation. If the remaining stacks still cover the original amount, validation continues in the original order. If a pawn or needed supply is gone, reopen the dialog and reselect. Driver assignment, reachability, cargo capacity and host ownership checks still apply. Test with an outside driver assigned in the dialog and travel supplies selected, then repeat after a stack disappears.

In 0.6.1 **Cabin access** adds group filters, name search and bulk assignment. **Collect floor items** on the interior cargo box gathers loose stacks in one host request.

In 0.6.0 a linked vehicle uses the shelf’s standard **Storage** tab and Adaptive Storage Framework’s own **Contents** tab. Both legs of cross-map hauling now request paths on the pawn’s colony clock, including when world time has advanced much farther. **Unload all** stays on the vehicle. **Cabin access** lets the owning colony decide who can enter each interior. The cargo box uses its base building graphic when Adaptive Storage has no custom layers. Cab seat storage refreshes skip the unsupported haul source notification.

In 0.4.2 the host checks for new and removed electrical devices every 60 ticks on the cabin's effective clock. A scan triggered from a different colony can no longer postpone those checks, and moving to an earlier clock triggers a fresh scan. VIF connects interior lamps to the cabin battery without an internal conduit. **Charge** replenishes the battery from fuel. RimWorld still controls startup delays, outages and energy use.

In 0.4.1 the host looks up the requesting player's colony before checking the Mule or another vehicle, crew, carried items and selected supplies. A player can form a caravan even when their multiplayer slot differs from their colony ID. The same check applies when packing jobs find replacement stacks and when moving cargo through the interior box.

Version 0.8.0 requires [Adaptive Storage Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3854181992) on every peer. Existing cargo boxes keep their identity and become one-cell shelves. One physical stack is either in vehicle inventory or on the cabin map. Keep a backup before saving with this version.

New interiors have a single open floor. The front wall on the right holds **Vehicle cab access**, the door to the driving cab. The separate exit on the left or bottom leads outside. The Mule now has 24 floor tiles instead of 21. The Goliath keeps its 9 × 9 deck with a clear center. Previously generated cabins keep their layout until you choose **Update interior**.

## Install and retrofit

1. Sync the same list on the server and every client. Load this package after the frameworks, Vanilla Vehicles Expanded, Tier 3, Walk the World compatibility and Caravan Planning when present. Keep VIF vehicle settings and size offsets identical. Check the log for `[MPCompat_VehicleInteriorFramework] Host retrofit, ownership, caravan and travel hooks ready.` If any peer reports unavailable protection, stop before loading.
2. Load a backup in multiplayer. At the vehicle's own settlement, park it, cancel caravan formation, undraft and disembark everyone. Ordinary cargo can stay on board.
3. Select the existing Mule and choose **Retrofit interior** or **Aménager l’intérieur**. Check the displayed dimensions and confirm once. Any controller of the owning colony can request this. The host checks membership, control, identity, location, size, movement, seats and existing links again.
4. Verify the door in both directions. Check the cargo, hit points and fuel. Save under a new name, reconnect and check for exactly one cabin. If creation is unconfirmed, check the host log and reload the backup before retrying.

Creation uses VIF's generator on the original vehicle and consumes no materials. The add-on does not rebuild vehicles, resize existing maps or batch-convert a save. Newly spawned vehicles follow VIF's automatic creation rules. The XML definitions also apply outside multiplayer while the package is enabled. Restore a pre-install backup to roll back safely.

## Update an existing interior

1. Open a backup in multiplayer. Park at your own settlement, undraft the vehicle, cancel packing and empty the seats. Furniture, cargo and the shelf can stay inside.
2. Select the vehicle outside and choose **Update interior** or **Moderniser l’intérieur**. Check the dimensions and proposed change before confirming. The host checks colony control, both map links and the current fixtures again.
3. If the command is disabled, clear the indicated tile or wait for the job to finish. Move any wall-mounted item off the affected wall first. For the Goliath, keep the old cab and the middle tile inside the right wall free.
4. After the update, check the cab door, exterior exit, furniture, shelf contents, storage settings and total load. Save under a new name and reconnect. Restore the backup if a change is unconfirmed.

The command recognizes 32 shaped plans from 0.2.0, ten divided plans from 0.2.1 and the 9 × 9 Goliath with a center cab. The same layouts in 0.3.0 are supported. It removes the original internal hull pieces or remounts the existing Goliath door. It keeps the original map, dimensions, shelf location, cargo, furniture and exterior exit. Older small cabins stay smaller than new builds.

The command disappears after a successful update. It also stays hidden for unrecognized dimensions, changed factory walls or mismatched doors. The original vehicle area expands over the opened tiles only if its name and coverage still match the generated area. Check your own allowed areas if restricted pawns cannot use the new space.

## Cabin access

Select a vehicle with an interior and choose **Cabin access** (**Accès à la cabine**). Check the pawns who may enter and choose **Apply**. Use **Clear list** and **Apply** to restore normal access. Existing vehicles start with an empty list. No Personal Doors dependency or retrofit is needed for an existing cabin.

- **Pawns** lists individuals directly. **Animals** and **Mechs** group individuals by species. Click a heading to expand or collapse it. The checkbox beside a heading assigns every member, including hidden rows. Click a fully checked heading's checkbox to unassign all its members. Counts show assigned and total members. A mixed checkbox marks a partial assignment.
- Search by name or species. **Assign visible** and **Unassign visible** apply only to individual rows shown after search and collapse. **Away** keeps absent assignments accessible. The status shows how many assignments are hidden. **Clear list** clears all groups. Only **Apply** sends changes to the host.
- With [LFS UI Rethemed Core](https://steamcommunity.com/sharedfiles/filedetails/?id=3832843406) active, the editor uses its search field, portraits, toggles, checkboxes and scroll view. Standard controls are available without LFS.
- The owning colony shares one list per interior. Choose from its pawns on the exterior map, in the cabin or in vehicle seats. Entries for absent pawns remain until removed. If another player changes the list first, reopen it to see their changes.
- The list covers direct orders, work and hauling into the cabin, carried pawns and stepping from a seat onto the cabin floor. A seat swap that would put an unassigned occupant inside is refused. Assign workers before requesting work inside. Delivering goods from outside without entering does not require access.
- Pawns already inside may stay or leave. Normal driver and passenger boarding, disembarking outdoors and emergency evacuation remain available. The list applies in multiplayer.

## Optional Stack gap support

Load [Stack gap](https://steamcommunity.com/sharedfiles/filedetails/?id=3071298014) on all peers before this patch. Open **Storage** on either the vehicle or its shelf. Both views edit the same limits and filter. Use matching Stack gap settings on every peer and keep soft ejection enabled. In multiplayer, guests cannot eject physical stacks locally by lowering limits or pasting settings. The host applies storage edits through the standard ColonyTogether XML sync.

A limit applies to the shelf. **Load Cargo** can still put extra goods into vehicle inventory up to the vehicle weight limit. On each transfer, only the amount accepted by Stack gap moves to the shelf. The remainder stays in inventory, counts toward weight and can be dropped from **Contents**. A manual deposit of a whole stack requires room for the entire stack.

## Cab door and cargo

- In a parked, undrafted vehicle outside caravan packing, select **Vehicle cab access** on the front wall inside the vehicle. Choose **Place cargo box** for a legacy cabin or **Move cargo box** to relocate its existing access point. Pick an empty floor tile with a free adjacent square. The host checks ownership, vehicle, cab door, old position and destination. Concurrent requests from the same starting point cannot create two boxes. The outside **Add cargo box** action can also find a free position automatically at home with empty seats.
- To drive, select an eligible pawn inside, right-click **Vehicle cab access** and choose **Enter cab**. VIF controls the boarding job, driver eligibility and seat swaps.
- Select a vehicle with a linked box outside and choose **Load Cargo**. Confirm the quantities in the normal Vehicle Framework dialog. The host enables the selected item types on that shelf. Cancelling before confirmation leaves the filter untouched. Cancelling an accepted hauling order keeps those filter changes. Existing quality, hit point and special filters still apply.
- Select **Storage** on the parked vehicle or its box to edit the same filter and priority. The default priority is Normal. New shelves start with the vehicle's eligible cargo types. Set a higher priority for automatic restocking or a lower one if haulers should prefer colony storage. A filter allows future hauling and does not reserve a fixed amount. With a usable entrance, VIF's connected map jobs can haul items and use them for work on either side.
- Select the vehicle outside and open **Contents** to search the stacks using Adaptive Storage. Stop and undraft the vehicle, then finish or cancel loading and caravan packing. Use the row controls to drop a specific quantity or a whole stack. To empty the vehicle, confirm **Unload all** on the vehicle itself. The exterior forbid checkbox is read-only. The host checks stack counts, ownership and reservations again. It places eligible stacks on clear ground within eight steps of the vehicle. Dropped stacks are forbidden to prevent immediate reloading. Allow them when ready.
- Unloading includes ordinary shelf and floor stacks and vehicle inventory. Pawns, their personal items, fixtures and nested containers stay aboard. A partial result reports how many stacks moved. Clear more space or move the vehicle and retry for the rest. A confirmation covers up to 2,048 stacks.
- The host moves eligible inventory stacks onto the shelf on a rare tick after delivery, outside active caravan packing. Items that fail the filter and special containers stay in vehicle inventory. The shelf has no fixed stack-count limit. Ordinary per-stack sizes still apply. Watch total kilograms on the shelf or vehicle cargo tab.
- Park and undraft the vehicle, finish caravan packing, then select the interior box and choose **Collect floor items** (**Ranger les objets**). The host gathers eligible loose stacks anywhere in this cabin and allows their item types in Storage. Shelves, stockpiles, forbidden or reserved items, nested containers and inaccessible cargo stay untouched. Each stack must fit the Stack gap limit in full. An overweight vehicle cannot collect. Moving floor items to the shelf does not add their weight a second time.
- The **Cargo box** command still supports manual transfers between the box and adjacent empty floor tiles while parked outside packing. It checks stack identity, ownership and reservations on the host. Moving the box using the cab door moves its stored items and keeps the filter. Finish conflicting jobs first.
- The limit uses Vehicle Framework's current cargo capacity, including stat changes. Loose cabin items, vehicle inventory and items in resident and seated pawns' inventories count once. Installed furniture, pawn body weight and contents hidden inside special storage buildings outside VIF's item list are excluded. Moving a stack between cabin and box does not free capacity. If overloaded, take cargo off the vehicle.
- Packing checks selected totals, individual units and the available capacity at delivery. An uneven fleet or unreachable items can still stall packing. Reduce or redistribute the load if needed. The departure checks include normal caravans, Walk the World, map exits and vehicle launches.

## Floor plans

The [32 layouts](Defs/VehicleLayouts.xml) use [one rectangular room per vehicle](tests/LayoutDesign.md). Removing dividers restores 52 tiles across ten models without changing the map dimensions. Floor counts include the tiles used by the cargo box and both door approaches. Leave the approaches free when furnishing. The RV and Trawler retain their native dimensions. Upgrades can change payload and roles independently of the floor. VIF handles custom sizes.

| Vehicle | Envelope | Floor tiles | Base cargo (kg) | Crew slots | Passenger slots |
| --- | --- | --- | --- | --- | --- |
| Badger | 8 × 6 | 48 | 260 | 2 | 4 |
| Bang Bus | 7 × 5 | 35 | 140 | 1 | 5 |
| Big Rig | 12 × 8 | 96 | 2200 | 1 | 1 |
| Bulldog | 7 × 4 | 28 | 100 | 2 | 0 |
| Bunsen | 6 × 4 | 24 | 80 | 2 | 0 |
| Burya | 9 × 6 | 54 | 180 | 3 | 0 |
| Cherokee | 14 × 8 | 112 | 4600 | 2 | 0 |
| Goliath | 9 × 9 | 81 | 840 | 6 | 4 |
| Hermano | 10 × 7 | 70 | 800 | 1 | 1 |
| Highwayman | 6 × 4 | 24 | 180 | 2 | 1 |
| Lightning | 6 × 5 | 30 | 240 | 1 | 1 |
| Louie | 9 × 6 | 54 | 780 | 1 | 5 |
| Marshal | 8 × 5 | 40 | 125 | 3 | 0 |
| Mosquito | 6 × 5 | 30 | 100 | 1 | 3 |
| Mule | 6 × 4 | 24 | 600 | 1 | 1 |
| Nomad | 7 × 5 | 35 | 380 | 1 | 3 |
| Paladin | 9 × 6 | 54 | 310 | 2 | 6 |
| Prowler | 4 × 4 | 16 | 220 | 1 | 0 |
| Roadkill | 5 × 4 | 20 | 60 | 1 | 0 |
| Roadrunner | 7 × 5 | 35 | 600 | 1 | 1 |
| RV | 11 × 7 | 77 | 550 | 1 | 1 |
| Scytheman | 7 × 4 | 28 | 120 | 1 | 0 |
| Smuggler | 8 × 4 | 32 | 460 | 1 | 3 |
| Snatcher | 8 × 5 | 40 | 200 | 1 | 5 |
| Springbok | 7 × 4 | 28 | 300 | 1 | 3 |
| Tango | 7 × 5 | 35 | 260 | 2 | 4 |
| Toad | 6 × 5 | 30 | 400 | 1 | 3 |
| Traveller | 4 × 4 | 16 | 300 | 1 | 1 |
| Trawler | 7 × 7 | 49 | 750 | 1 | 1 |
| Udar | 8 × 5 | 40 | 125 | 3 | 0 |
| Wagon | 6 × 4 | 24 | 320 | 1 | 3 |
| Wisent | 8 × 6 | 48 | 600 | 1 | 9 |

Dirtbike, Charley, Dinghy, Frog and Warbird remain excluded. Base values are from the recorded vehicle definitions. Upgrades and other mods may change them. These layouts do not add seats or enable land crossings for aircraft.

## Multiplayer behavior and limitations

- The host creates interiors in the vehicle faction's context and records pocket ownership. When colony clocks are enabled, exterior changes queue a clock and tick-list migration on the host. A detached interior can run on its own clock.
- Guest formation and reform submit a bounded selection including seats and item counts. The host checks current vehicle links, permissions, route and crew and starts VIF's packing job. Only selected interiors and the exterior can supply substitute cargo. Keep crew and interior occupants in one colony. Mixed factions, prisoners, unverified owners, off-surface routes or unsupported cargo may cause a refusal. Caravan Planning continues to use the native dialog rows.
- The optional Walk the World integration checks the same cabin through departure and arrival. World-tile lookups ignore co-located vehicle interiors. Existing land vehicle, crew, terrain and quest restrictions still apply.
- During closure the host tries to move pawns to their colony and loose items to the vehicle's colony. Unresolved destinations can leave a closing map pending. Spawned shelf items use the loose-item recovery path. Built fixtures and hidden contents in other containers are outside it. Unload before scrapping a vehicle.

## Live test checklist

With two colonies at different speeds, park a charged Mule away from exterior conduits. Build a floor lamp inside, let 300 cabin ticks pass, and check light and battery use on the host and a guest. Rebuild the lamp after crossing to a slower map, then try a depleted battery and reconnect.

Compare a previously generated cabin with a new Mule and Goliath. Submit the same upgrade from two players in the owning colony. Check one change and one refusal. Try a foreign request, a blocked door and a wall light on a partition. Confirm no change on refusal, then repeat as a guest on a clear layout. Walk from the exterior exit to the cab door without crossing the box. Have a guest enter the cab, drive, disembark inside and confirm that the other colony cannot control the vehicle. Check the same doors and cargo totals after reconnecting. On an armed vehicle, confirm that a turret can reload after its ammunition moves to the shelf.

Use a guest, another player in the same colony and a separate colony. Try simultaneous retrofit, a foreign request and an occupied vehicle. Verify one map after reconnect. Pack with a seated driver, a pawn on the interior floor and a partial item stack. Change tabs, cancel and retry, travel normally and reform. Check edge and quest travel separately with different colony speeds. Verify pawn count, needs, cargo, exit links and control after return, save and reconnect. Test a destroyed vehicle only on a disposable copy. Check ordinary caravans and the five excluded models too.

Collapse Animals and Mechs, search for one worker and assign visible. Verify hidden assignments survive on both peers. Select one member of a species and verify the partial checkbox. Toggle that species twice and verify that the checkbox assigns and clears its entire group. Clear the list and apply. Collect distant floor items from a guest while a stack is reserved and another is in a stockpile. Check the exclusions, shelf filter, Stack gap limit and unchanged total weight after reconnecting.

Assign one worker in **Cabin access**. Verify that only this worker enters by order and for hauling, that both can still board ordinary seats and exit, and that a second vehicle stays open. Check the list on another client, after travel and after a save and reload. Clear it and repeat entry with the other worker.

Test **Contents** and **Storage** on a parked vehicle in a camp. Drop part of one stack and confirm its total across both maps. Confirm **Unload all** from a guest while a second player changes one stack. Verify no duplicates, no dropped personal gear and matching load after rejoining. Check the existing shelf is visible after restyling and entering the cabin.

Select a parked Mule with a legacy cargo box. Cancel an unconfirmed Load Cargo selection, then accept only steel. Check the same filter on both maps. Confirm the right quantity is delivered once, with the same total mass before and after the host moves it to the shelf. Try more than three stacks, a partial load, simultaneous haulers, a denied item type, an exterior construction job and an interior cooking job. Save, rejoin and verify totals and filter settings on both clients.

In a legacy cabin, have two players place or move the box concurrently. Check one box remains after reconnect. Test a blocked square, a foreign colony, deposit and withdrawal at capacity, upgraded capacity and a one-unit overload. Confirm the same cargo totals after moving the box and travelling.

In a test vehicle, carry building supplies through the portal in both directions while colony time lags behind world time. Try a partially full shelf with Stack gap and change the limit from another client. Verify the amount, empty space and filter after reconnecting.

The host logs **Cabin construction stalled** once per uninterrupted stall if the same frame and construction job show no progress in consecutive samples 240 cabin ticks apart. The warning records the exact work values and path state. It leaves the construction job and materials untouched.

## Offline probes

Set `RW_GAME` to the game directory and `RW_WS` to the RimWorld Workshop content directory. Build with the LFS Core 1.7 Workshop assembly available under RW_WS. Run in this module with the sibling compatibility packages built. Use the repository build properties for nonstandard game paths. The test project forwards legacy Unity types to the game's stubs only in the probe.

```powershell
dotnet build tests/Probe.csproj -c Release -m:1
dotnet tests/bin/Release/net10.0/Probe.dll
dotnet tests/bin/Release/net10.0/Probe.dll --startup
dotnet tests/bin/Release/net10.0/Probe.dll --startup --standalone
dotnet tests/bin/Release/net10.0/Probe.dll --standalone
dotnet tests/bin/Release/net10.0/Probe.dll --startup --lfs
# With the optional Stack gap 1.7 files installed
dotnet tests/bin/Release/net10.0/Probe.dll --startup --stack-gap --lfs
dotnet tests/bin/Release/net10.0/Probe.dll --startup --stack-gap
dotnet tests/bin/Release/net10.0/Probe.dll --startup --standalone --stack-gap
```

These checks use installed assemblies and XML, simulated data and an isolated startup harness. They do not generate a real map or open a network session.
