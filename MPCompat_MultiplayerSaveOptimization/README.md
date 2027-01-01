# [AE-MPCompat] - RimWorld Multiplayer - Save Optimization

Version 0.2.0 · `mpcompat.multiplayersaveoptimization` · experimental for RimWorld 1.7 and the recorded Multiplayer 0.64 build.

## Existing worlds

Keep a backup. Sync the same mod on host and guests, then load the world on the host. Cleanup runs in memory at host startup. The next normal save writes the smaller ranch section. No console command or file conversion is needed. The patch also checks completed map removals and runs a fallback check before dedicated server saves.

Multiplayer creates a set of auto-slaughter rules per map and colony. Even abandoned temporary maps can leave a complete set of default rules behind. A set is eligible only when its map ID is below RimWorld’s next allocated ID, absent from the host’s map list, and every entry has all five limits at -1 and both options off. A zero limit is a real setting. Loaded maps, including vehicle interiors, keep every rule and the original list objects. A customized set stays intact even if the map is absent. Empty or inconsistent map snapshots skip cleanup.

This uses the original Multiplayer save format. Removing the patch leaves saved worlds readable by the original mod. Restore the backup to recover discarded default records. Mods that archive entire maps outside the loaded map list or reuse map IDs need separate testing.

## Dedicated saves in 0.2.0

Manual saves and autosaves issued by the dedicated server use the native XML writer with indentation disabled. The change applies only inside its exact game writer, including a cooperative worker and any synchronous retry. Client saves, join captures, settings and reads keep their original code paths.

Vanilla Gravship Expanded is optional. For Workshop 3609835606, module `ff245636-2536-4ac5-8d2a-6bc52c05d7d2`, its native loader reconstructs an absent `vacBarrierColorGrid` from the default color. The writer skips only a complete grid with every channel exactly equal to that default. A single custom cell, invalid length or different assembly keeps the original serializer. Nothing changes in the live grid. Keep the same Gravship build for the reload test.

## Reading the host log

Match the save number across lines. All durations are in milliseconds.

- `elapsedMs` spans the dedicated request through completion. `gateMs` measures the sliced hold, from CT's start timestamp to the start of its finish callback. `mainTailMs` covers the finish callback including any retry, or the whole synchronous request when there is no separate hold.
- `sliceWorkMs` and `maxStepMs` come from CT's capture and main-thread step timers. `gcPauseMs` counts process-wide GC pauses during this interval. These measurements overlap.
- `writeMs` and `sectionsMs` cover the last exact write attempt, excluding time parked between slices. The sections are exclusive, sorted by elapsed work, and include I/O and GC. Maps includes things. Other includes writing outside the named sections. These are elapsed times, not CPU samples.
- `tickGapMs` follows on the next completed world tick. It includes normal tick cadence and any other delays. No recent tick, a world change or a long wait after release makes this measurement unavailable. A paused game may leave the line pending. This does not measure network latency.

## Verification

Look for `[MPCompat_MultiplayerSaveOptimization]` in the host log. Compare removed and retained groups, save size, elapsed SaveGame time and the guest’s update gap. Wall time includes cooperative yields. Timing one section offline cannot predict the total pause. The patch leaves Multiplayer’s tick hold, file publication, autosave interval and 1,024-group guard unchanged.

1. On a disposable world set a non-default rule in one colony and a zero limit in another. Connect a guest and compare both views.
2. Visit and abandon a temporary map. Save twice, reload and reconnect. Verify colonies and vehicle interiors retain their settings. Check for unexpected growth or repeated cleanup.
3. Save a map with default barriers and another with a customized barrier. Reload and verify colors, then repeat with a manual save.
4. Compare saves at the same speed and player count. Live validation is pending.

## Offline probe

With `RW_GAME` set to the game directory and `RW_WS` to Workshop content for app 294100, run from this module.

```powershell
dotnet build tests/Probe.csproj -c Release
dotnet tests/bin/Release/net10.0/Probe.dll
dotnet tests/bin/Release/net10.0/Probe.dll <path-to-a-disposable-copy.rws>
```

The optional input is opened read-only. The probe extracts only ranch data and map metadata and uses synthetic animal definitions with the installed Multiplayer classes and RimWorld serializer. The synthetic run exercises customized limits, compact XML, the real cooperative capture and retry with simulated game contents, and an optional native Gravship grid round trip. Neither run starts a live host or loads the complete world.
