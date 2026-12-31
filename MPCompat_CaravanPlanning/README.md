# [AE-MPCompat] - Caravan Planning

Version 0.2.1 · `manaether.aetherion.caravanplanning` · [Français](LISEZ-MOI.md)

Experimental for RimWorld 1.7.5041 and Harmony. This standalone mod targets Form Caravan, Reform Caravan and trade windows. It has no saved state and sends no multiplayer commands. It has not been tested in a live multiplayer game.

## What changes

- On open or reset, group stacks by their outer item definition before the game compares them. A quantity edit checks row membership and reuses the candidates for provisions, beds and escort mechs. Counts, sleeping slots, nutrition, weight and departure rules stay live. Each visible cargo row shares its stack total and item mass only while it draws.
- Caravan rows skip the layout-only pass and leave decorative columns to repaint. Left-clicking a quantity arrow binds the release to the same arrow and item using the recorded press and release positions. Dragging to a different item cancels the click. Unchanged quantities within stock limits skip repeated assignments during input and repaint.
- Vanilla trade and Trade UI Revised can reuse each side’s total within a row of 16 or more stacks. Custom trade subclasses keep their original count logic. On the recorded ColonyTogether 0.64 build, both trading windows reuse item candidates while the map list is unchanged. Pawn inventories and offer eligibility are checked every pass. The MMO window reuses stable label ordering. Event rooms index multiple remote item lookups for one refresh. Other ColonyTogether builds keep the original stock queries.
- Host-side offers, prices, validation and settlement are unchanged. Trade UI Revised binding requires the in-game Unity loader for full verification.

- When ColonyTogether refreshes a Vehicle Framework vehicle, the open seat dialog and confirmed assignments can retain references to old seats. The integration reconnects each existing assignment to a unique matching seat on the same vehicle, using the saved ID and role. It never boards a pawn or grants control.

- During a dialog pass, the market value comparer reads the value of each item once. Original sort priorities, tie behavior and selection remain in place.
- Food and arrival estimates can reuse one successful walking route search during that same pass. Each receives its own path to dispose. The estimate calculations, pathfinder and Vehicle Framework vehicle routes are unchanged.
- Automatic supplies skip non-bed stacks in the loop that counts sleeping places. The game still chooses provisions, validates weight and adjusts escort mechs.
- The game log reports passes taking at least 80 ms, up to once every ten seconds. Search for `[Caravan Planning]`. The line includes the GUI event, total time, sorting, quantity-change processing, food, ETA and route search times in milliseconds. It also reports the list, row count, quantity controls, item icon and label, mass, other columns, other estimates, in-dialog rebuilds and bottom buttons. Nested measurements overlap. The timings cover the caravan dialog and exclude network replication.

## Installation and test

For the optional seat fix, open Form Caravan as a guest with the Mule’s driver already aboard. Wait through several updates and check the seat stays filled. Repeat with an empty Mule and assign the driver in the dialog. Confirm the seats, reopen the dialog and verify the departing crew. Run the offline probe with `-- --seats --ct` to simulate both refreshes using the installed Vehicle Framework and ColonyTogether assemblies.

If you installed the former `CaravanPlanning` folder, close RimWorld and the server and move that folder outside Mods before installing. The package ID and DLL are unchanged, so keep only one copy.

Install `MPCompat_CaravanPlanning` through RimWebSort or copy its folder into RimWorld/Mods and enable it after Harmony and Vehicle Framework if present. For multiplayer, synchronize the same version and load order on the server and clients before starting them. Disable it for rollback.

On a test copy, compare the same party, inventory and route with and without the mod. Open Items, switch to Travel Supplies and back, and change a quantity in small and large steps. Repeat with automatic supplies off, and when reforming. Check sorting, quantities, food, mass, destination, arrival estimate, vehicle routes and the final multiplayer manifest. A slow pass with little time in the named sections needs further investigation.

On foot and with a vehicle, press an item quantity arrow, move to the same arrow on another row, then release. Both counts should stay as they were. Click one arrow normally, move away after release, and check that only its own row changes. Type a quantity, scroll, and check the item icons and tooltips.

Run a test trade with a multi-stack item on both sides. Change amounts, cancel, then reopen after moving stock. Check the sort order, live quantities and totals. Repeat with a player trade and an event room, including a change to the other player’s offer.

## Verification

Run `dotnet run --project Tests/Probe.csproj -c Release` with `RW_GAME` set to the game directory and `RW_WS` to the Workshop content directory for RimWorld. Add `-- --ct` to run with the recorded ColonyTogether and API assemblies loaded. This checks assembly coexistence outside a running session. Neither assembly is required by the mod.

The probe installs the hooks against real RimWorld methods with simulated price and path results. A 512-row market-value test went from 9,980 getter calls to 512 with identical ordering. The grouping fixture reduced comparisons from 2,098,176 to 5,120 for 4,096 stacks with identical rows. These counts measure work in the fixtures. Live frame time still needs measurement.
