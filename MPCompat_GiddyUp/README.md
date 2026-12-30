# [MPCompat] Giddy-Up - Riders and Mounts

Version 1.0.0 for RimWorld 1.7 and ColonyTogether 0.63 (API v11). Experimental. The [build record](compat.json) lists the exact files used in offline tests. A live test with two colonies is pending.

## Installation

Install this folder on the server and each client. Load after Harmony, ColonyTogether and [Giddy-Up 2 - Continued 2.2.5](https://steamcommunity.com/sharedfiles/filedetails/?id=3674332861). If you play with [MIM WH40k Core 378.1.0](https://steamcommunity.com/sharedfiles/filedetails/?id=3092884094), load the fix after it too. Both features check the installed assemblies at startup. An unrecognized Giddy-Up build disables this module. A missing or unrecognized MIM build leaves only the rider display fix enabled.

### Rider appears underneath the animal

Giddy-Up measures the height of the animal's back from the side texture. A dedicated server can read an empty texture and store a negative offset equal to half the difference between one tile and the sprite height. For an adult Redmaw with a 2.6-tile sprite that gives −0.8. A 2.7-tile yak gives −0.85.

The guest checks for this exact result and substitutes a positive local Giddy-Up cache entry for the same animal kind and life stage. The rider, world draw position and name all use the same height. Facing-specific adjustments still apply. If the local cache is unavailable or invalid, the original value remains. No save conversion or remount is required.

### Rider or passerby trapped by a mounted drakesteed

A Redmaw spans three cells. MIM's path planner already permits a pawn inside its footprint to leave. Its extra collision rule can then mark the same animal as a blocker, repeatedly interrupting movement.

On the multiplayer host the fix skips that extra block for a one-cell pawn already inside the rotated footprint of a creature with an active Giddy-Up rider. It preserves the original game verdict. Pawns approaching from outside, vehicles, unmounted creatures and other maps keep their ordinary rules. The fix issues no move orders and changes no jobs, faction permissions or saved mount data.

## Verification

With the [repository build paths](../README.md#run-the-checks) set, run from this module's directory.

```powershell
dotnet build Source/MPCompat_GiddyUp.csproj -c Release
Set-Location tests
dotnet run --project Probe.csproj -c Release
dotnet run --project Probe.csproj -c Release -- --mim
dotnet run --project Probe.csproj -c Release -- --older-api
```

The optional `--baseline` switch omits this fix to reproduce the failures. The harness runs the installed Giddy-Up readers and optionally the installed MIM path and collision methods. It supplies test pawns, role flags, a simulated local height cache, the original collision verdict and downstream drawing stubs. It does not simulate a complete pathfinding tick or render the game.

For a live check, use a copy of a world with separate colonies. Confirm the saddle and label from both clients, turn in all four directions, then save and reconnect with the rider mounted. With MIM, move a rider past another pawn and confirm each can leave a shared cell. Verify unrelated traffic still routes around the animal. This fix does not address unmounted pawn movement after deselection.
