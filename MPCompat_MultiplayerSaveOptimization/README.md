# [AE-MPCompat] - RimWorld Multiplayer - Save Optimization

Version 0.1.0 · `mpcompat.multiplayersaveoptimization` · experimental for RimWorld 1.7 and the recorded Multiplayer 0.64 build.

## Existing worlds

Keep a backup. Sync the same mod on host and guests, then load the world on the host. Cleanup runs in memory at host startup. The next normal save writes the smaller ranch section. No console command or file conversion is needed. The patch also checks completed map removals and runs a fallback check before dedicated server saves.

Multiplayer creates a set of auto-slaughter rules per map and colony. Even abandoned temporary maps can leave a complete set of default rules behind. A set is eligible only when its map ID is below RimWorld’s next allocated ID, absent from the host’s map list, and every entry has all five limits at -1 and both options off. A zero limit is a real setting. Loaded maps, including vehicle interiors, keep every rule and the original list objects. A customized set stays intact even if the map is absent. Empty or inconsistent map snapshots skip cleanup.

This uses the original Multiplayer save format. Removing the patch leaves saved worlds readable by the original mod. Restore the backup to recover discarded default records. Mods that archive entire maps outside the loaded map list or reuse map IDs need separate testing.

## Verification

Look for `[MPCompat_MultiplayerSaveOptimization]` in the host log. Compare removed and retained groups, save size, elapsed SaveGame time and the guest’s update gap. Wall time includes cooperative yields. Timing one section offline cannot predict the total pause. The patch leaves Multiplayer’s tick hold, file publication, autosave interval and 1,024-group guard unchanged.

1. On a disposable world set a non-default rule in one colony and a zero limit in another. Connect a guest and compare both views.
2. Visit and abandon a temporary map. Save twice, reload and reconnect. Verify colonies and vehicle interiors retain their settings. Check for unexpected growth or repeated cleanup.
3. Compare saves at the same speed and player count. Live validation is pending.

## Offline probe

With `RW_GAME` set to the game directory and `RW_WS` to Workshop content for app 294100, run from this module.

```powershell
dotnet build tests/Probe.csproj -c Release
dotnet tests/bin/Release/net10.0/Probe.dll
dotnet tests/bin/Release/net10.0/Probe.dll <path-to-a-disposable-copy.rws>
```

The optional input is opened read-only. The probe extracts only ranch data and map metadata and uses synthetic animal definitions with the installed Multiplayer classes and RimWorld serializer. The synthetic run exercises customized limits. Neither run starts a live host or loads the complete world.
