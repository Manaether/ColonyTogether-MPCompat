# [AE-MPCompat] - Caravan Planning

Version 0.1.0 · `manaether.aetherion.caravanplanning` · [Français](LISEZ-MOI.md)

Experimental for RimWorld 1.7.5041 and Harmony. This standalone mod targets the vanilla Form Caravan and Reform Caravan dialog. It has no saved state and sends no multiplayer commands. It has not been tested in a live multiplayer game.

## What changes

- During a dialog pass, the market value comparer reads the value of each item once. Original sort priorities, tie behavior and selection remain in place.
- Food and arrival estimates can reuse one successful walking route search during that same pass. Each receives its own path to dispose. The estimate calculations, pathfinder and Vehicle Framework vehicle routes are unchanged.
- Automatic supplies skip non-bed stacks in the loop that counts sleeping places. The game still chooses provisions, validates weight and adjusts escort mechs.
- The game log reports passes taking at least 80 ms, up to once every ten seconds. Search for `[Caravan Planning]`. The line includes total time, sorting, quantity-change processing, food, ETA and route search times in milliseconds. Route search is nested in an estimate. The numbers should not be added together. The timings exclude work outside the dialog, such as network replication.

## Installation and test

If you installed the former `CaravanPlanning` folder, close RimWorld and the server and move that folder outside Mods before installing. The package ID and DLL are unchanged, so keep only one copy.

Install `MPCompat_CaravanPlanning` through RimWebSort or copy its folder into RimWorld/Mods and enable it after Harmony and Vehicle Framework if present. For multiplayer, synchronize the same version and load order on the server and clients before starting them. Disable it for rollback.

On a test copy, compare the same party, inventory and route with and without the mod. Open Items, switch to Travel Supplies and back, and change a quantity in small and large steps. Repeat with automatic supplies off, and when reforming. Check sorting, quantities, food, mass, destination, arrival estimate, vehicle routes and the final multiplayer manifest. A slow pass with little time in the named sections needs further investigation.

## Verification

Run `dotnet run --project Tests/Probe.csproj -c Release` with `RW_GAME` set to the game directory and `RW_WS` to the Workshop content directory for RimWorld. Add `-- --ct` to run with the recorded ColonyTogether and API assemblies loaded. This checks assembly coexistence outside a running session. Neither assembly is required by the mod.

The probe installs the hooks against real RimWorld methods with simulated price and path results. A 512-row market-value test went from 9,980 getter calls to 512 with identical ordering. This measures calls, not elapsed time in a modded colony.
