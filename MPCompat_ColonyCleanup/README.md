# [AE-MPCompat] - RimWorld Multiplayer - Colony Cleanup

Version 1.2.0 · `mpcompat.colonycleanup` · experimental for RimWorld 1.7 and RimWorld Multiplayer (ColonyTogether) 0.64.

Enable the same package on the server and every client after Harmony and RimWorld Multiplayer. If installed, put LFS Factions and its compatibility module before this one. The included v11 facade talks to CT host API 12. The patch checks the CT assembly identifier recorded in [compat.json](compat.json) and disables itself on an unreviewed build.

## Diplomacy

ColonyTogether's retirement flag controls visibility. A colony whose players disconnect temporarily stays visible. Retired entries disappear from CT diplomacy and the vanilla and LFS faction lists. A faction that still has an active colony stays listed. The host rejects stale diplomatic orders involving retired colonies.

The module keeps faction records, history and existing relationships intact. ColonyTogether’s `colony` command lists active colonies. A retired colony can still have a settlement on the world map. Repeating `removecolony` cannot clear it.

## Clear an abandoned camp

After leaving a camp, move any caravan off the tile. Select the **abandoned camp** marker on the world map, choose **Clear abandoned camp**, verify the tile and confirm **Remove marker**. This removes the marker before its normal timeout. It cannot restore the old map or recover items. Back up the save first.

The host verifies current colony membership and matches the marker’s faction to one active, founded colony. A connected host, full Admin or Super Admin can also clear another player's abandoned camp. Spectators cannot clear camps. Active camps, landmarks, NPC sites, quest targets, occupied tiles and maps that are loaded or loading are protected. A camp must have exactly the normal timeout component with an active timer. A missing or ambiguous colony match requires administrator access.

## Reuse a settlement tile

1. Back up the server save. Test this first on a disposable copy.
2. As a connected, non-spectating host, full Admin or Super Admin, select the site on the world map. Move caravans off the tile first.
3. Choose **Clear retired settlement** for a former colony’s regular settlement, or **Clear abandoned site** for an abandoned player marker. Check the tile and, for a retired settlement, the name. Select **Remove marker** to confirm. Restore the backup to undo it.
4. Wait for the host response and the marker to disappear. Send a caravan to the tile and settle normally. The new map starts fresh. RimWorld and CT settlement limits, terrain rules and other placement checks still apply.

The host checks the sender’s current rights and rechecks the ID, tile, faction and creation tick. All actions require a vanilla player site on the root surface. A loaded map, another world object on the tile, an active colony on that tile or a live quest targeting it blocks removal. Abandoned settlement markers must have no quest tags or components.

For a regular settlement, the host requires a single matching retired, founded colony with no registered map, no pending move and no other settlement in the faction. It checks the colony name and any retained location. A missing historical tile is normal after retirement. Maps currently loading, residents, trader stock, active trade requests, active Simple Warrants and unrecognized components block cleanup. The only allowed quest tags are exact `QuestN.map` references to historical quests that have ended and finished cleanup. Missing or ambiguous quest records block removal.

The host detaches only the confirmed empty settlement through the world object holder. It leaves the faction and its history in place. There is no background cleanup. CT distributes world object changes through its usual updates. Disabling the mod restores normal diplomacy visibility and does not recreate cleared sites.

## Verification

Run from the module folder in the source repository with .NET 10, `RW_WS` pointing to the RimWorld Workshop content root and `RW_GAME` to the game directory. Check the repository's `Directory.Build.props` paths. The diplomacy probe also loads LFS Factions.

```powershell
dotnet build tests/Probe.csproj -c Release
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($mode in 'startup','markers','admin','diplomacy','commands') {
    dotnet tests/bin/Release/net10.0/Probe.dll "--$mode"
    if ($LASTEXITCODE) { throw "Probe failed in $mode" }
}
```

Offline checks use the installed assemblies with a simulated mod pack, lobby, world objects and requests. The startup check exercises CT registration. The command checks intercept destruction and detachment. They simulate the Simple Warrants request flag and check the installed component interface when available.

Live verification is pending. On a disposable world, compare host and guest diplomacy with a retired and a disconnected colony. Check spectator and player access, cancel a removal, revoke rights during confirmation, and move a caravan onto the tile before confirming. Test all three site types as a remote admin. Test camp cleanup as a member and as an unrelated player. Confirm that a disconnected active colony has no removal button. Check guest updates, reconnect, reload the save and verify that the selected site stays gone, other settlements remain intact and normal settlement works.
