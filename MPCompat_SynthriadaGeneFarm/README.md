# [AE-MPCompat] - The Dead Man's Switch - Synthriada

Experimental add-on for [The Dead Man's Switch - Synthriada](https://steamcommunity.com/sharedfiles/filedetails/?id=3835512735). Package ID `mpcompat.synthriadagenefarm`. Targets RimWorld 1.7 and ColonyTogether 0.63/API v11.

## Installation

Copy the complete module to RimWorld's Mods folder on all seats, enable the same build after Harmony, ColonyTogether, Synthriada and the existing MPCompat Dead Man's Switch (if enabled). Keep a disposable test save until the following multiplayer checks pass.

## Fixes

- The operation dialogs previously called native `TryStartGeneTheft`, `TryStartStrip`, `TryStartCopy`, `TryStartMutate` and `TryStartRebuild` directly. They now relay an operation descriptor to the host, along with bounded IDs/definitions for input genepacks, selected genes and occupants. Cancellation is also relayed.
- The host authenticates the acting ColonyTogether player, rejects spectators and unauthorized farm access, resolves all selections from the live farm's connected occupants/available packs, and validates gene identities, selection shape and busy state. The original methods still handle ingredients, eligibility, timing, outcome and saved state.
- During separated-colony operation, both a connected pod and its occupant must belong to the farm's group for the occupant to be eligible. Only the farm group's pods contribute to complexity. Available packs and the stored genes used by operation scoring follow the same ownership checks. A pack with no explicit owner is eligible when its actual container belongs to the farm's group. Source selection and consumption recheck those rules. Ingredient stacks must belong to the farm's group, including on shared maps.
- Keep the farm's native gameplay tick on the host. For native code using Faction.OfPlayer, propagate the farm's colony scope through host operations, tick and cost preview. No change outside multiplayer.
- The relay activates after Harmony hooks, the host action and all local window rules are accepted and compatibility is declared. If installation fails, the module removes its Harmony hooks. ColonyTogether v11 has no API to withdraw registrations already accepted during startup, so a previously registered action stays inert and rejects calls before authorization, message routing or native operation execution.

## Validation / limitations

Follow the [shared build steps](../README.md#run-the-checks) to set `RW_GAME`, `RW_WS` and `RW_REPO`. From the repository root, run `dotnet run --project MPCompat_SynthriadaGeneFarm/Tests/Probe.csproj -c Release`. The probe also loads the [Dead Man’s Switch add-on](../MPCompat_DeadManSwitch/README.md) and the original DMS, Fortified and Exosuit assemblies.

The Release probe in `Tests/Probe.csproj` loads the installed dependency assemblies and exercises Harmony hook binding, malformed operation descriptors and ownership comparison. It simulates action and window registration refusals and a late installation exception. It invokes the captured RPC during and after failed installation, then checks that an authenticated host call reaches the native abort path after successful installation. The probe also reads stored genes and occupants from the installed farm code with linked packs and pods of different ownership. It covers powered containers, unowned packs in owned containers, conflicting pack and holder owners, and shared multiplayer and solo behavior. Cross-seat message transport, progress display, windows, refusals and late-join replication require in-game checks.

1. With two separate colonies sharing a map, mount one farm per colony. Link another colony's gene bank and pod, and give only that colony the required material stacks. Verify that its packs do not change the farm's stored-gene count or chance, and its pod does not contribute to complexity or expose its occupant as a target. Repeat with a farm-owned pawn inside the foreign pod. Place the farm group's own stacks, packs and pod, then verify the preview, payment, action start and progress on the host.
2. Start each of the five operation types from the guest. Compare input/output, completion and costs on both peers. Try unavailable source pack, moved pawn, stale selection and a second operation while busy; reject without charging twice. Cancel via the guest, confirm host stops exactly once.
3. Save during an operation, rejoin and verify state resumes, then completes on the host only; inspect guest progress display.
4. Repeat with players in the same colony and verify co-owned farm access. Confirm singleplayer remains unmodified.

Not covered: Mech customization parameter and modification-queue commits, fitting pod entry/menu actions beyond native compatibility, global DMS Occultech sanction and fleet/deviant hunt state, and other Synthriada bosses/events.

Source: [Source/](Source/) · [Tests/](Tests/) · [compat.json](compat.json).
