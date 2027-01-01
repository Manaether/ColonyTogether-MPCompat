# [AE-MPCompat] - Caravan Planning

Version 0.5.0 · `manaether.aetherion.caravanplanning` · [Français](LISEZ-MOI.md)

Experimental for RimWorld 1.7.5041 and Harmony. This standalone mod targets Form Caravan, Reform Caravan and trade windows. It has no saved state and sends no multiplayer commands. It has not been tested in a live multiplayer game.

## What changes

- On the verified Multiplayer 0.64 build, stack matching during a rebuild and automatic draft quantities use Multiplayer's own local lookup scope. This avoids repeating mod state snapshots during comparisons and automatic supply calculations. The scope ends before manual input or dispatch. The game still rebuilds current inventory on each open. Other Multiplayer builds and single player keep their original capture behavior.
- Search the client log for `[Caravan Planning] open ms`. Each initial build reports time in PostOpen, pawn and item collection, selection, the number of local lookup scopes and the row count. The total excludes time before PostOpen and the first draw. Compare several opens from the same world settlement, then change stock, reopen and check quantities and the final manifest.

- Form Caravan and Reform Caravan show each animal’s sex and biological age in whole years. A named animal reads `Daisy, muffalo (female, 4)`. Numbered animals keep their existing species label. Ages below a year show `0`. Search, sorting, colonist labels and trading keep their original text. This adapts [arl85’s feature from Tiny Tweaks](ThirdPartyNotices.md) and needs no extra mod.
- On open or reset, group stacks by their outer item definition before the game compares them. A quantity edit checks row membership and reuses the candidates for provisions, beds and escort mechs. Counts, sleeping slots, nutrition, weight and departure rules stay live. Each visible cargo row shares its stack total and item mass only while it draws.
- The game keeps its four quantity buttons so DragSelect can hook them in either load order. Ordinary left clicks use the recorded press and release positions. A held drag uses DragSelect's row decisions and releases without an extra click.
- Unrelated cargo rows reserve their text field IDs during input. A consumed tab click skips quantity handling and known keyboard focus routes typing to one row. Repaint still draws every visible field. Unrecognized focus, pawns, custom transferables and out-of-range counts retain native handling. The slow-pass log includes `skipped`, the number of quantity controls bypassed.
- Quantity edits reuse the candidate lists while the underlying rows and stacks are unchanged. The first caravan repaint asks RimWorld for its global food filter so that seat confirmation need not create it during a multiplayer settings check. Food choices, inventory counts and carrying limits remain live.
- Vanilla trade and Trade UI Revised can reuse each side’s total within a row of 16 or more stacks. Custom trade subclasses keep their original count logic. On the recorded ColonyTogether 0.64 build, both trading windows reuse item candidates while the map list is unchanged. Pawn inventories and offer eligibility are checked every pass. The MMO window reuses stable label ordering. Event rooms index multiple remote item lookups for one refresh. Other ColonyTogether builds keep the original stock queries.
- Host-side offers, prices, validation and settlement are unchanged. Trade UI Revised binding requires the in-game Unity loader for full verification.

- When ColonyTogether refreshes a Vehicle Framework vehicle, the open seat dialog and confirmed assignments can retain references to old seats. The integration reconnects each existing assignment to a unique matching seat on the same vehicle, using the saved ID and role. It never boards a pawn or grants control.

- During a dialog pass, the market value comparer reads the value of each item once. Original sort priorities, tie behavior and selection remain in place.
- Food and arrival estimates can reuse one successful walking route search during that same pass. Each receives its own path to dispose. The estimate calculations, pathfinder and Vehicle Framework vehicle routes are unchanged.
- Automatic supplies skip non-bed stacks in the loop that counts sleeping places. The game still chooses provisions, validates weight and adjusts escort mechs.
- The game log reports passes taking at least 80 ms, up to once every ten seconds. Search for `[Caravan Planning]`. The line includes the GUI event, total time, sorting, quantity-change processing, food, ETA and route search times in milliseconds. It also reports the list, row count, quantity controls, item icon and label, mass, other columns, other estimates, in-dialog rebuilds and bottom buttons. Nested measurements overlap. The timings cover the caravan dialog and exclude network replication.

## Installation and test

Check a named animal and a numbered animal in both caravan windows. Compare their sex and age with their info cards. Hover over a clipped name to see the full label.

For the optional seat fix, open Form Caravan as a guest with the Mule’s driver already aboard. Wait through several updates and check the seat stays filled. Repeat with an empty Mule and assign the driver in the dialog. Confirm the seats, reopen the dialog and verify the departing crew. Run the offline probe with `-- --seats --ct` to simulate both refreshes using the installed Vehicle Framework and ColonyTogether assemblies.

If you installed the former `CaravanPlanning` folder, close RimWorld and the server and move that folder outside Mods before installing. The package ID and DLL are unchanged, so keep only one copy.

Install `MPCompat_CaravanPlanning` through RimWebSort or copy its folder into RimWorld/Mods and enable it after Harmony and Vehicle Framework if present. For multiplayer, synchronize the same version and load order on the server and clients before starting them. Disable it for rollback.

On a test copy, compare the same party, inventory and route with and without the mod. Open Items, switch to Travel Supplies and back, and change a quantity in small and large steps. Repeat with automatic supplies off, and when reforming. Check sorting, quantities, food, mass, destination, arrival estimate, vehicle routes and the final multiplayer manifest. A slow pass with little time in the named sections needs further investigation.

On foot and with a vehicle, click a steel arrow and move away after release. Verify that only steel changes. With DragSelect enabled, hold and drag through several rows, then release without an extra increment. Without DragSelect, releasing over another item should cancel the click. Type a quantity in a lower row, scroll, switch tabs and verify the counts and keyboard focus.

Run a test trade with a multi-stack item on both sides. Change amounts, cancel, then reopen after moving stock. Check the sort order, live quantities and totals. Repeat with a player trade and an event room, including a change to the other player’s offer.

## Verification

Use `-- --ct --seats --drag` or `-- --ct --seats --drag-last` to install the Workshop DragSelect quantity patch before or after this mod in the probe. The tests simulate pointer input against the DragSelect hook. The 28-row fixture checks input routing and field IDs. It does not measure live frame time.

Run `dotnet run --project Tests/Probe.csproj -c Release` with `RW_GAME` set to the game directory and `RW_WS` to the Workshop content directory for RimWorld. Add `-- --ct` to run with the recorded ColonyTogether and API assemblies loaded. This checks assembly coexistence outside a running session. Neither assembly is required by the mod.

The probe installs the hooks against real RimWorld methods with simulated price and path results. A 512-row market-value test went from 9,980 getter calls to 512 with identical ordering. The grouping fixture reduced comparisons from 2,098,176 to 5,120 for 4,096 stacks with identical rows. These counts measure work in the fixtures. Live frame time still needs measurement.
