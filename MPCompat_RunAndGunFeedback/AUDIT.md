# Pending visual feedback, RimWorld 1.7 / ColonyTogether 0.63

## Native code review
- RunAndGun Continued (3562365100, 1.7/Assemblies/RunAndGun.dll) creates a native Command_Toggle on Pawn.GetGizmos. Its isActive delegate reads CompRunAndGun.isEnabled.
- ColonyTogether ships RunAndGunMultiplayer.Startup. Buttons wraps the real Toggle Action with a registered local delegate calling RequestToggle; this sends the registered SetMovingFire RPC, v1, [Pawn, desired bool]. SetMovingFire validates ControlRefusal for CurrentPlayer, the pawn being drafted and CompRunAndGun.IsValid, then sets the component on the host. NativeButtons uses the same component value to render. Since this action bypasses NativeGizmoRelay, CT's generic OrderEcho.Toggled is not reached.
- NativeGizmoRelay already echoes other non-draft Command_Toggle clicks through OrderEcho (selection/choice key, clears on rejection, replica sequence or five-second expiry). OrderEchoToggleBox temporarily adjusts the drawn checkbox via a prefix and restores it with a finalizer. Search and Destroy (3232242247) uses genuine native Command_Toggle buttons; its ordinary buttons already use this path. Do not send an additional RPC or blindly override its native actions. If the delay is specific to Spellbook, CT's native-client mode or multi-selection, reproduce to distinguish it from state replication.
- Run and Hide (2022480344) has no Command_Toggle or other custom gizmo in its assembly. Its only gameplay patch is CellFinderLoose.GetFleeDest, selecting a BunkerSpot/AnimalBunkerSpot. No visual toggle patch is warranted. If a separate defensive button is affected, identify the exact label.

## Fix
This module checks the installed official methods and RPC IL contract before hooking anything. On a client, it substitutes only RequestToggle's call to the existing host-authoritative action with the same ID/version/arguments; there is still one RPC. No host handler replaced and no extra action registered. The affected pawn must be locally controllable. A pending display entry is keyed by game, local player and pawn ID, expires after five seconds, and rolls back on terminal failure or uncertain delivery. Accepted requests remain displayed until the component actually agrees; a late response cannot clear a newer request. Repeat clicks on the same pawn wait for the pending request; other pawns are not blocked. The UI temporarily shows the desired checkbox and awaiting-server description strictly inside Command_Toggle.GizmoOnGUI, restoring original fields in a finalizer. The native component and jobs never receive optimistic mutations. Solo and host paths unchanged.

## Validation
Build and isolated probe against the installed 1.7 assemblies using:
    $env:RW_WS='C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
    dotnet build .\MPCompat_RunAndGunFeedback\Source\MPCompat_RunAndGunFeedback.csproj -c Release
    dotnet run --project .\MPCompat_RunAndGunFeedback\tests\Probe.csproj -c Release

The probe covers real target signatures and original RPC contract; Harmony binding and native prefix execution with simulated transport; response/replication ordering, rejection, uncertainty, timeout, game/local-player scope, duplicate clicks, independent pawns, unauthorized controller, and visual restoration on exceptions.

## Live test required
1. Host + client, same modlist including this module. Draft a suitable ranged pawn. Toggle RunAndGun as guest and confirm immediate checkbox and eventually the real state on both computers. Compare timing to host.
2. Repeat rapidly before ack: pending second click is ignored; once settled, another click toggles normally. Confirm multiple distinct pawns in group toggles operate independently.
3. Change selection, map, reconnect; no stale display on another pawn/other session. If authority changes between click and receipt, confirmed server rejection restores real state.
4. Repeat Search and Destroy with a single selected drafted pawn, then through Spellbook/multiple pawns. CT native echo is already present; if lag persists, record exact client mode, selected units, surface and timings. No claim of live compatibility yet.
5. For Run and Hide, identify the actual button label (this installed mod only adds bunker/flee behavior).
