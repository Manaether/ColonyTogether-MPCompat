# [AE-MPCompat] - RimWorld Multiplayer - Colony Cleanup

Version 1.0.0 · `mpcompat.colonycleanup` · experimental for RimWorld 1.7 and RimWorld Multiplayer (ColonyTogether) 0.64.

Enable the same package on the server and every client after Harmony and RimWorld Multiplayer. If installed, put LFS Factions and its compatibility module before this one. The included v11 facade talks to CT host API 12. The patch checks the CT assembly identifier recorded in [compat.json](compat.json) and disables itself on an unreviewed build.

## Diplomacy

ColonyTogether's retirement flag controls visibility. A colony whose players disconnect temporarily stays visible. Retired entries disappear from CT diplomacy and the vanilla and LFS faction lists. A faction that still has an active colony stays listed. The host rejects stale diplomatic orders involving retired colonies.

The module keeps faction records, history and existing relationships intact. A regular settlement belonging to a retired colony can still appear on the world map.

## Reuse a tile

1. Back up the server save. Test this first on a disposable copy.
2. As a connected, non-spectating host, full Admin or Super Admin, select an **abandoned settlement** on the world map. Move caravans off the tile before clearing it.
3. Choose **Clear abandoned site** and check the tile number. Select **Remove marker** to confirm. The action is irreversible in play. Restore the backup to undo it.
4. Wait for the host response and the marker to disappear. Send a caravan to the tile and settle normally. The new map starts fresh. RimWorld and CT settlement limits, terrain rules and other placement checks still apply.

The host checks the sender's current rights and rechecks the marker ID, tile, faction and creation tick. Only a vanilla abandoned player settlement on the root surface qualifies. The host refuses a loaded map, another world object on the tile, an active or pending CT site, quest tags, live quest look or selection targets, or unexpected marker components. A failed verification blocks the operation. Ordinary settlements, abandoned camps and NPC ruins are ineligible.

Only the confirmed marker is destroyed. CT distributes world object changes through its usual updates. No background cleanup runs. Disabling the mod restores normal diplomacy visibility and does not recreate cleared markers.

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

Offline checks use the installed assemblies with a simulated mod pack, lobby, world objects and requests. The startup check exercises CT registration. The command checks intercept destruction.

Live verification is pending. On a disposable world, compare host and guest diplomacy with a retired and a disconnected colony. Check spectator and player access, cancel a removal, revoke rights during confirmation, and move a caravan onto the tile before confirming. Then clear an eligible marker as a remote admin, reconnect, reload the save and verify that the marker stays gone and normal settlement works.
