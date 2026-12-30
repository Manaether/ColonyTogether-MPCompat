# [AE-MPCompat] - RimWorld Multiplayer - Pawn Motion

Experimental for RimWorld 1.7 and the verified ColonyTogether 0.63 and 0.64 builds (bundled API v11 facade, host APIs v11 and v12). See [tested builds](compat.json).

Install this folder on the dedicated server and all clients after Harmony and ColonyTogether. Only the dedicated process installs the runtime hooks. The module stays inactive on unverified ColonyTogether builds. This module is independent of Giddy-Up and Mana Odyssey.

## What it changes

The pawn, weapon and label can all move together when a previously settled hit animation is replayed. RimWorld's visual update fades recoil by 0.018 tiles per tick and limits the initial displacement to 0.35 tiles. A pawn outside the host camera can retain its original offset after a guest has already seen the complete animation.

This module limits how long ColonyTogether reports the same impulse in motion updates. Each new impact resets the timer, even if its direction and strength match the previous one. The duration begins at the first network sample, uses the pawn's own colony clock and lasts at most 20 ticks. The check applies to the outgoing offset only. It leaves movement orders, selection brackets, hit events, the host's drawing state and saved data alone.

## Verification

The offline test runs ColonyTogether's installed motion capture and guest recoil receiver with a simulated packet refresh. It supplies test pawns, role, clock and replica lookup. It reproduces a settled recoil replay on an unpatched refresh. Whether a particular selection change causes that packet in a live session still needs confirmation.

With the [repository build paths](../README.md#run-the-checks) set, run from this module's directory.

```powershell
dotnet build Source/MPCompat_PawnMotion.csproj -c Release
Set-Location tests
dotnet run --project Probe.csproj -c Release
dotnet run --project Probe.csproj -c Release -- --desktop
```

Use `--baseline` to reproduce the unpatched replay. It exits with five failed expiration checks on both tested builds. With a scratch ColonyTogether assembly carrying an unknown module version ID, use `--unknown-build` to verify that both hooks stay inactive on a dedicated process. For a live test, let a colonist finish a melee attack and stand still. Select and deselect several times while watching the weapon and label against a fixed tile. Repeat on a second colony running at a different speed. Verify that fresh hits still animate and that reconnecting does not cause a recurring jump. If the motion persists, record whether it occurs while the colony is paused.
