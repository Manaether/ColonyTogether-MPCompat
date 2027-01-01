# [AE-MPCompat] - Vehicle Interior Framework

Experimental 0.2.1 for RimWorld 1.7 and the recorded Multiplayer 0.64, Vehicle Framework and [Vehicle Interior Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3184281714) builds. Use a disposable copy of the campaign. Live multiplayer testing is pending.

Version 0.2.1 adds a row and column to 29 custom plans and two of each to the Goliath for a single center tile. The native RV and Trawler dimensions stay the same. The Scytheman has a clear central aisle. The Roadrunner has a complete 4 × 5 bed and 2 × 5 cab. The updated DLL places the Goliath driver seat at RimWorld’s center tile on its 9 × 9 deck. Other models retain their wall mounts. Existing maps retain their original walls, contents and dimensions.

## Install and retrofit

1. Sync the same list on the server and every client. Load this package after the frameworks, Vanilla Vehicles Expanded, Tier 3, Walk the World compatibility and Caravan Planning when present. Keep VIF vehicle settings and size offsets identical. Check the log for `[MPCompat_VehicleInteriorFramework] Host retrofit, ownership, caravan and travel hooks ready.` If any peer reports unavailable protection, stop before loading.
2. Load a backup in multiplayer. At the vehicle's own settlement, park it, cancel caravan formation, undraft and disembark everyone. Ordinary cargo can stay on board.
3. Select the existing Mule and choose **Retrofit interior** or **Aménager l’intérieur**. Check the displayed dimensions and confirm once. Any controller of the owning colony can request this. The host checks membership, control, identity, location, size, movement, seats and existing links again.
4. Verify the door in both directions. Check the cargo, hit points and fuel. Save under a new name, reconnect and check for exactly one cabin. If creation is unconfirmed, check the host log and reload the backup before retrying.

Creation uses VIF's generator on the original vehicle and consumes no materials. The add-on does not rebuild vehicles, resize existing maps or batch-convert a save. Newly spawned vehicles follow VIF's automatic creation rules. The XML definitions also apply outside multiplayer while the package is enabled. Restore a pre-install backup to roll back safely.

## Driver seat and cargo

- In a parked, undrafted vehicle outside caravan packing, select the **driver seat inside the cabin**. Choose **Place cargo box** for a legacy cabin or **Move cargo box** to relocate its existing access point. Pick an empty floor tile with a free adjacent square. The host checks ownership, vehicle, seat, old position and destination. Concurrent requests from the same starting point cannot create two boxes. The outside **Add cargo box** action can also find a free position automatically at home with empty seats.
- To drive, select an eligible pawn inside, right-click the driver seat and choose **Enter cab**. VIF controls the boarding job, driver eligibility and seat swaps.
- Select the box and choose **Cargo box**. Deposit a whole loose stack from the floor directly beside it or withdraw a stack to an empty neighboring tile. Diagonal tiles, reserved or forbidden deposits and nested containers are excluded. Transfers require the vehicle to be on a map and outside caravan packing. The box accesses the vehicle inventory, so moving it leaves that inventory intact.
- The limit uses Vehicle Framework's current cargo capacity, including stat changes. Loose cabin items, vehicle inventory and items in resident and seated pawns' inventories count once. Installed furniture, pawn body weight and contents hidden inside special storage buildings outside VIF's item list are excluded. Moving a stack between cabin and box does not free capacity. If overloaded, take cargo off the vehicle.
- Packing checks selected totals, individual units and the available capacity at delivery. An uneven fleet or unreachable items can still stall packing. Reduce or redistribute the load if needed. The departure checks include normal caravans, Walk the World, map exits and vehicle launches.

## Floor plans

The [32 layouts](Defs/VehicleLayouts.xml) use [rectangular rooms](tests/LayoutDesign.md) sized for the cabin. Twenty-two have a single open floor. Ten have two compartments joined by a clear passage. No default floor tile requires crossing the cab or cargo box. Floor counts include the access tiles, cargo point and any passage, and exclude internal partitions and the outer wall. The RV and Trawler retain their native dimensions. Higher tiers generally offer more space within each class. Vehicle upgrades affect cargo and roles without resizing the cabin. If custom dimensions differ from the default, the cabin keeps a single rectangular floor.

| Vehicle | Envelope | Floor tiles | Base cargo (kg) | Crew slots | Passenger slots |
| --- | --- | --- | --- | --- | --- |
| Badger | 8 × 6 | 48 | 260 | 2 | 4 |
| Bang Bus | 7 × 5 | 35 | 140 | 1 | 5 |
| Big Rig | 12 × 8 | 89 | 2200 | 1 | 1 |
| Bulldog | 7 × 4 | 28 | 100 | 2 | 0 |
| Bunsen | 6 × 4 | 24 | 80 | 2 | 0 |
| Burya | 9 × 6 | 49 | 180 | 3 | 0 |
| Cherokee | 14 × 8 | 105 | 4600 | 2 | 0 |
| Goliath | 9 × 9 | 81 | 840 | 6 | 4 |
| Hermano | 10 × 7 | 64 | 800 | 1 | 1 |
| Highwayman | 6 × 4 | 24 | 180 | 2 | 1 |
| Lightning | 6 × 5 | 30 | 240 | 1 | 1 |
| Louie | 9 × 6 | 54 | 780 | 1 | 5 |
| Marshal | 8 × 5 | 40 | 125 | 3 | 0 |
| Mosquito | 6 × 5 | 30 | 100 | 1 | 3 |
| Mule | 6 × 4 | 21 | 600 | 1 | 1 |
| Nomad | 7 × 5 | 35 | 380 | 1 | 3 |
| Paladin | 9 × 6 | 54 | 310 | 2 | 6 |
| Prowler | 4 × 4 | 16 | 220 | 1 | 0 |
| Roadkill | 5 × 4 | 20 | 60 | 1 | 0 |
| Roadrunner | 7 × 5 | 31 | 600 | 1 | 1 |
| RV | 11 × 7 | 71 | 550 | 1 | 1 |
| Scytheman | 7 × 4 | 25 | 120 | 1 | 0 |
| Smuggler | 8 × 4 | 32 | 460 | 1 | 3 |
| Snatcher | 8 × 5 | 40 | 200 | 1 | 5 |
| Springbok | 7 × 4 | 28 | 300 | 1 | 3 |
| Tango | 7 × 5 | 35 | 260 | 2 | 4 |
| Toad | 6 × 5 | 30 | 400 | 1 | 3 |
| Traveller | 4 × 4 | 16 | 300 | 1 | 1 |
| Trawler | 7 × 7 | 43 | 750 | 1 | 1 |
| Udar | 8 × 5 | 40 | 125 | 3 | 0 |
| Wagon | 6 × 4 | 24 | 320 | 1 | 3 |
| Wisent | 8 × 6 | 43 | 600 | 1 | 9 |

Dirtbike, Charley, Dinghy, Frog and Warbird remain excluded. Base values are from the recorded vehicle definitions. Upgrades and other mods may change them. These layouts do not add seats or enable land crossings for aircraft.

## Multiplayer behavior and limitations

- The host creates interiors in the vehicle faction's context and records pocket ownership. When colony clocks are enabled, exterior changes queue a clock and tick-list migration on the host. A detached interior can run on its own clock.
- Guest formation and reform submit a bounded selection including seats and item counts. The host checks current vehicle links, permissions, route and crew and starts VIF's packing job. Only selected interiors and the exterior can supply substitute cargo. Keep crew and interior occupants in one colony. Mixed factions, prisoners, unverified owners, off-surface routes or unsupported cargo may cause a refusal. Caravan Planning continues to use the native dialog rows.
- The optional Walk the World integration checks the same cabin through departure and arrival. World-tile lookups ignore co-located vehicle interiors. Existing land vehicle, crew, terrain and quest restrictions still apply.
- During closure the host tries to move pawns to their colony and loose items to the vehicle's colony. Unresolved destinations can leave a closing map pending. Built fixtures and contents of storage buildings are outside the loose-item recovery path. Unload before scrapping a vehicle.

## Live test checklist

Use a guest, another player in the same colony and a separate colony. Try simultaneous retrofit, a foreign request and an occupied vehicle. Verify one map after reconnect. Pack with a seated driver, a pawn on the interior floor and a partial item stack. Change tabs, cancel and retry, travel normally and reform. Check edge and quest travel separately with different colony speeds. Verify pawn count, needs, cargo, exit links and control after return, save and reconnect. Test a destroyed vehicle only on a disposable copy. Check ordinary caravans and the five excluded models too.

In a legacy cabin, have two players place or move the box concurrently. Check one box remains after reconnect. Test a blocked square, a foreign colony, deposit and withdrawal at capacity, upgraded capacity and a one-unit overload. Confirm the same cargo totals after moving the box and travelling. Have a guest enter the cab from inside, drive, disembark and reboard.

## Offline probes

Set `RW_GAME` to the game directory and `RW_WS` to the RimWorld Workshop content directory. Run in this module with the sibling compatibility packages built. Use the repository build properties for nonstandard game paths. The test project forwards legacy Unity types to the game's stubs only in the probe.

```powershell
dotnet build tests/Probe.csproj -c Release -m:1
dotnet tests/bin/Release/net10.0/Probe.dll
dotnet tests/bin/Release/net10.0/Probe.dll --startup
dotnet tests/bin/Release/net10.0/Probe.dll --startup --standalone
```

These checks use installed assemblies and XML, simulated data and an isolated startup harness. They do not generate a real map or open a network session.
