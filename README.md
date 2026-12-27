# ColonyTogether-MPCompat

Community compatibility fixes for **RimWorld 1.7** and **ColonyTogether 0.63** (`Rimworld.Multiplayer`, API v11). Pick the add-ons that match your mod list. Each folder works as a local RimWorld mod alongside the original mod.

This project grew out of preparations for a three-player campaign where each colony follows a different progression path. A guest needs to issue orders from their own screen, two players sharing a colony need to see the same gameplay state, and a research unlock in one colony should stay there. The fixes here address specific cases where those expectations break.

**[Install a fix](#install-a-fix)** · [Browse 35 modules](#module-index) · [Review a fix for ColonyTogether](#upstream-review) · [Build and test](#building-from-source)

> **Experimental builds.** A passing probe checks a particular code path in isolation. Use a disposable world to verify host, guest, observer and reconnect behavior before trusting a campaign save. See the [multiplayer test checklist](THREE-COLONIES-TESTS.md).

## Install a fix

1. Find the affected mod in the [index](#module-index). Read its linked README and `compat.json` for dependencies, covered actions and known gaps. For example, [LFS Work](MPCompat_LfsWork/README.md) handles pawn schedules. [LFS Player Preferences](MPCompat_LfsPlayerPreferences/README.md) handles personal presets.
2. Back up the host save, mod list and previous add-on folders. Close the game and dedicated server. Use the same repository revision and matching target mods on every machine.
3. Copy each selected **whole folder** into the local `RimWorld/Mods/` directory on the server and every client. For example, the file should end up at `Mods/MPCompat_WalkTheWorld/About/About.xml`. Keep the original Workshop files intact. The repository root is a collection of mods.
4. Enable each add-on after its dependencies, including Harmony, RimWorld, ColonyTogether and its target mod where applicable. LFS add-ons also need UI Rethemed Core. Check the module README for exceptions such as the XML-only Robotics patch.
5. Check startup logs for a refused registration or a missing patch target. Reproduce the issue on a fresh world and repeat with the fix enabled. Confirm the result from a guest account, then save on the host and reconnect.

**Updating or removing a fix.** Stop all instances and change builds together. Keep the old folders outside the active Mods directory to avoid duplicate package IDs. Some modules persist state or create world objects. To roll back, restore the previous mod set and its matching pre-test save. Never assume a newer save can load without its dependencies.

## AI disclosure

OpenAI Codex and multiple AI agents generated portions of the C# patches, tests and documentation. AI also helped inspect installed assemblies, trace reported failures and review changes. The campaign requirements and player reports guide that work. AI review can miss incorrect assumptions, especially around host permissions, timing and save migration. Each module should be judged by its source, reproducible tests and observed multiplayer results.

## Upstream review

This is an independent project. The long-term goal is to share individual fixes with the ColonyTogether developers through their Discord for possible inclusion directly in the multiplayer mod. Players can try each standalone fix and contribute test results before it is proposed for review. No upstream endorsement or acceptance is implied.

**Example for maintainers — [Walk the World](MPCompat_WalkTheWorld/README.md).** A guest on a same-PC dedicated server reported that reaching the map edge did nothing. The draft state during that incident is unknown. One plausible cause is that the original departure check reads the selection during a simulation tick. The guest owns the selection while the server runs that tick. [EdgeUI](MPCompat_WalkTheWorld/Source/EdgeUI.cs) collects the local intent. [Startup](MPCompat_WalkTheWorld/Source/Startup.cs) sends a versioned action. [HostTravel](MPCompat_WalkTheWorld/Source/HostTravel.cs) checks the sender, every pawn and the adjacent tile. [SettlementTravel](MPCompat_WalkTheWorld/Source/SettlementTravel.cs) handles the separate NPC choices. The [probe](MPCompat_WalkTheWorld/tests/Program.cs) simulates transfers. [Dedicated guest tests](THREE-COLONIES-TESTS.md#experimental-edge-relay) cover what still needs an in-game run.

For a Discord report or integration proposal, share **one reproducible issue at a time**.

- Link the exact revision and module. Include RimWorld, ColonyTogether, target mod versions and the smallest load order that reproduces it.
- Describe who controls the colony, who clicked, what the host observed and what changed with the add-on. Separate player reports, code inspection, isolated checks and live results. Remove player identifiers and private paths from logs.
- Point to the smallest relevant hook, payload and permission checks. Flag internal API calls, Harmony ordering, persistent fields and any migration risks. An upstream implementation may be able to replace a reflection bridge with direct access.
- Compare the native fix with the standalone add-on disabled. Test refusal, replay, save/load and reconnect before retiring the add-on. Avoid running two handlers for the same action.

## Module index

Achtung forced work, DMS lifter launches, renunciation and extradition, WH40k pod drops and LFS Work schedules use action version 2. Personal portrait reordering and Walk the World edge travel use version 3.

The 34 C# add-ons include source and prebuilt assemblies. The remaining module is XML only. The API column highlights dependencies on ColonyTogether internals that may change between builds. Coverage is limited to the listed behavior.

### Gameplay and travel

| Module | Package ID | Target mod (Workshop) | API use | Scope |
| --- | --- | --- | --- | --- |
| [`MPCompat_Achtung`](MPCompat_Achtung/README.md) | `mpcompat.achtung` | Achtung! (`730936602`) | Pure API v11 | Relays map-bound forced work, draft changes, thorough cleaning, firefighting and portal entry. Preserves forced-job state on reload. Movement uses ColonyTogether ordered jobs. |
| [`MPCompat_BulletSounds`](MPCompat_BulletSounds/README.md) | `mpcompat.bulletsounds` | Bullet Sounds (3806470380) | Optional native audio bridge | Experimental source-context replay, local listener mix and duplicate suppression. |
| [`MPCompat_DeadManSwitch`](MPCompat_DeadManSwitch/README.md) | `mpcompat.deadmanswitch` | The Dead Man's Switch (`3819799478`) | API v11 | Relays lifters, permits, Exosuit and Fortified actions. Validates extradition quest ownership. Global sanctions/hunts remain unresolved. |
| [`MPCompat_ManaOdysseyOwnClocks`](MPCompat_ManaOdysseyOwnClocks/README.md) | `mpcompat.manaodyssey.ownclocks` | MANA ODYSSEY (`3846855664`) | API v11 + optional `ClockBridge.cs` | Restores native spell orders and visual sync on the verified 1.0.5.1 and CT 0.63 builds. Clamps `CompManaCast` mana to `[0, MaxMana]` with non-negative elapsed ticks, repairs negative saved mana on host/SP load, and resolves per-map `OwnClocks` ticks for mana and cooldowns. |
| [`MPCompat_RealisticWater`](MPCompat_RealisticWater/README.md) | `mpcompat.realisticwater` | Realistic Water (`3836456822`) | Pure API v11 | Keeps rendering caches local and repairs missing or incorrectly sized client textures. Flow is optional outside rivers and floods. |
| [`MPCompat_RimCitiesQuestContext`](MPCompat_RimCitiesQuestContext/README.md) | `mpcompat.rimcities.questcontext` | RimCities | Optional native bridge | Experimental context-aware quest caching and destination selection. |
| [`MPCompat_RunAndGunFeedback`](MPCompat_RunAndGunFeedback/README.md) | `mpcompat.runandgun.feedback` | RunAndGun - Continued (3562365100) | API v11 + optional native bridge | Experimental client-side pending feedback. Existing host action remains authoritative. |
| [`MPCompat_SearchAndDestroyFeedback`](MPCompat_SearchAndDestroyFeedback/README.md) | `mpcompat.searchanddestroy.feedback` | Search and Destroy (Continued) (3232242247) | API v11 + optional native bridge | Experimental live lookup of cached pawn state, prompt authoritative publication, and single-selection visual echo. |
| [`MPCompat_Spellbook`](MPCompat_Spellbook/README.md) | `mpcompat.spellbook` | Spellbook (`3727983758`) | API v11 | Experimental shared per-pawn groups, ordering, visibility, save/restore and nested gizmo owner routing. Includes Spirits self-casts. Live verification required. |
| [`MPCompat_SynthriadaGeneFarm`](MPCompat_SynthriadaGeneFarm/README.md) | `mpcompat.synthriadagenefarm` | DMS - Synthriada | API v11 | Experimental validated host operation relays and owned materials. Live UI/replication checks required. |
| [`MPCompat_WH40k`](MPCompat_WH40k/README.md) | `mpcompat.wh40k` | MIM - WH40k Core (`3092884094`) | API v11 | Relays pods, aircraft, crew, bills, paint and requisitions. Persists requisition cooldowns by ownership group. |
| [`MPCompat_WalkTheWorld`](MPCompat_WalkTheWorld/README.md) | `mpcompat.walktheworld` | Walk the World (`3546716725`) | API v11 + CT ownership | Experimental guest edge travel, allied visits, visitor departures, NPC raids and caravan trade visits. Requires matching v3 actions. |

### Progression and research

| Module | Package ID | Target mod (Workshop) | API use | Scope |
| --- | --- | --- | --- | --- |
| [`MPCompat_ProgressionAgriculture`](MPCompat_ProgressionAgriculture/README.md) | `mpcompat.progressionagriculture` | Progression: Agriculture (`3418017359`) | API v11 + optional ownership context | Experimental per-colony-group crop unlocks, with server-saved seed progression. |
| [`MPCompat_ProgressionRoboticsQuests`](MPCompat_ProgressionRoboticsQuests/README.md) | `mpcompat.progressionrobotics.quests` | Progression Robotics | Optional native bridge | Experimental owner-scoped delayed research quests. Separate from the XML startup fix. |
| [`MPCompat_ProgressionRobotics`](MPCompat_ProgressionRobotics/README.md) | `mpcompat.progressionrobotics` | Progression: Robotics (`3736402055`) | XML only | Conditional missing FernySpacerStart tag. No automatic research grants. |
| [`MPCompat_TechAdvancing`](MPCompat_TechAdvancing/README.md) | `mpcompat.techadvancing` | Tech Advancing / Progression Gravship | API v11 + optional native bridge | Experimental owner-keyed technology levels from CT research banks. Scoped research costs and gravship gates. |
| [`MPCompat_VisualProgression`](MPCompat_VisualProgression/README.md) | `mpcompat.visualprogression` | Visual Progression Framework | API v11 + optional Tech Advancing bridge | Experimental thread-local production markers and local colony artwork, preserving native item styles and stacks. |

### LFS UI Rethemed

| Module | Package ID | Target mod (Workshop) | API use | Scope |
| --- | --- | --- | --- | --- |
| [`MPCompat_LfsAnimals`](MPCompat_LfsAnimals/README.md) | `mpcompat.lfs.animals` | [LFS] UI Rethemed - Animals (`3831602102`) | API v11 + optional `PolicyBridge.cs` | Registers `AnimalsHelp`, `AutoSlaughterWindow`, and `RenameWindow` as local windows and filters `FoodRestrictionDatabase.AllFoodRestrictions` per colony. |
| [`MPCompat_LfsAssign`](MPCompat_LfsAssign/README.md) | `mpcompat.lfs.assign` | [LFS] UI Rethemed - Assign (`3852278467`) | API v11 + optional `PolicyBridge.cs` | Registers `AssignHelp` as a local window and filters apparel, food, drug, and reading `PolicyKind.Policies` lists per colony. |
| [`MPCompat_LfsColonistCard`](MPCompat_LfsColonistCard/README.md) | `mpcompat.lfs.colonistcard` | [LFS] UI Rethemed - Colonist Card (`3828206639`) | API v11 + optional `PolicyBridge.cs` | Filters `PawnPolicies.All` (`Apparel`, `Food`, `Drugs`, `Reading`) per colony while keeping the selected pawn's current policy. |
| [`MPCompat_LfsColonistPortrait`](MPCompat_LfsColonistPortrait/README.md) | `mpcompat.lfs.colonistportrait` | [LFS] UI Rethemed - Colonist Portrait (`3847790828`) | Pure API v11 | Persists per-player portrait order and groups in the host save, registers local group editors, and relays group draft actions through host validation. |
| [`MPCompat_LfsCore`](MPCompat_LfsCore/README.md) | `mpcompat.lfs.core` | [LFS] UI Rethemed - Core (`3832843406`) | Pure API v11 | Registers all concrete non-`MainTabWindow` `Window`/`ThemedPopup` subclasses across loaded `UIRethemed*` assemblies as local windows, preventing `ChoiceMenu.Draw` crashes from `GenericWindowMirror`. |
| [`MPCompat_LfsFactions`](MPCompat_LfsFactions/README.md) | `mpcompat.lfs.factions` | [LFS] UI Rethemed - Factions (`3832850311`) | Pure API v11 | Transpiles `Faction.IsPlayer` checks in `FactionData`, `FactionList`, and `FactionsTab` to compare against `Faction.OfPlayerSilentFail` so other players' colonies stay visible. |
| [`MPCompat_LfsHistory`](MPCompat_LfsHistory/README.md) | `mpcompat.lfs.history` | [LFS] UI Rethemed - History (`3830774158`) | API v11 + optional `HistoryBridge.cs` | Splits Statistics cards, Archive list, Graph/Milestone tales, Combat threats (with persisted map owners in `LfsHistoryColonyData`), and host `WorkRecord` ticking per colony. |
| [`MPCompat_LfsIdeology`](MPCompat_LfsIdeology/README.md) | `mpcompat.lfs.ideology` | [LFS] UI Rethemed - Ideology (`3834172773`) | Pure API v11 | Registers `GridPicker` as a local window and transpiles `Find.Maps` in `IdeoData` (`Places`, `Styles`, `Rituals`, `AnytimeTarget`) to exclude other players' colony maps. |
| [`MPCompat_LfsInspectorTabs`](MPCompat_LfsInspectorTabs/README.md) | `mpcompat.lfs.inspectortabs` | [LFS] UI Rethemed - Inspector Tabs (`3825029855`) | API v11 + optional `PolicyBridge.cs` | Marks `HealthFolds` fields local, registers `GearCompareWindow` as local, relays partial `GearStrip` orders/items via a validated host action with `SendNow`, and filters `HealthTab.OpenFoodMenu` food policies per colony. |
| [`MPCompat_LfsMainBar`](MPCompat_LfsMainBar/README.md) | `mpcompat.lfs.mainbar` | [LFS] UI Rethemed - Main Bar (`3826865706`) | API v11 + optional `ClockSpeedBridge.cs` | Registers `ButtonColorPicker`, `IconPicker`, `ScenarioWindow`, and `SearchCard` as local, displays own-colony clock speed via `ColonyClockOwnSpeed.Speed()`, and transpiles `GenDate.DaysPassed` to `DaysPassedSinceSettle`. |
| [`MPCompat_LfsNotifications`](MPCompat_LfsNotifications/README.md) | `mpcompat.lfs.notifications` | [LFS] UI Rethemed - Notifications (`3827650605`) | API v11 + optional `NotificationBridge.cs` | Filters Letters, Messages (when `messagesWithAlerts` is enabled), Alerts, and Calendar/Due Soon events per player before LFS priority-800 GUI patches. |
| [`MPCompat_LfsPlants`](MPCompat_LfsPlants/README.md) | `mpcompat.lfs.plants` | [LFS] UI Rethemed - Plants (`3854696459`) | API v11 + internal ownership checks | Registers `PlantPicker` as local, opens it directly on clients, dispatches zone/thing plant changes through validated host actions, and updates `GetPlantDefToGrow` optimistically. |
| [`MPCompat_LfsPlayerPreferences`](MPCompat_LfsPlayerPreferences/README.md) | `mpcompat.lfs.playerpreferences` | LFS Architect, Schedule, Work | API v11 | Experimental player-keyed server save/restore for favorites, schedule/work presets and work role labels. Validated explicit schedule application. |
| [`MPCompat_LfsQuests`](MPCompat_LfsQuests/README.md) | `mpcompat.lfs.quests` | [LFS] UI Rethemed - Quests (`3829391880`) | API v11 + optional `QuestBridge.cs` | Enables a themed "My colony" toggle by default, synchronized with `ColonyQuestOverview.OwnOnly`, filters tabs/counts via `ColonyQuestOverview.Visible`, appends affiliation tags, hides the stray vanilla checkbox, and guards dismiss/delete ownership. |
| [`MPCompat_LfsResearch`](MPCompat_LfsResearch/README.md) | `mpcompat.lfs.research` | [LFS] UI Rethemed - Research (`3856674104`) | API v11 + internal host and cheat checks | Fixes `MultiplayerCompat.Active` pause gating, registers 6 research popup windows as local, isolates `ResearchQueue` per colony (`LfsResearchColonyQueues`), scopes host ticks, and relays all 13 `QueueActions` via a validated `ColonyScope` host action. |
| [`MPCompat_LfsSaves`](MPCompat_LfsSaves/README.md) | `mpcompat.lfs.saves` | LFS UI Rethemed - Saves | API v11 | Prevents LFS custom save-side effects in MP. ColonyTogether remains responsible for host saves. Solo remains unchanged. |
| [`MPCompat_LfsWildlife`](MPCompat_LfsWildlife/README.md) | `mpcompat.lfs.wildlife` | [LFS] UI Rethemed - Wildlife (`3828731834`) | API v11 + internal ownership checks | Routes Hunt/Tame toggles in `WildlifeActions.Mark` through a validated host action, renders optimistic state in `WildlifeData.Read`, and refreshes via `WildlifeData.SetDirty`. |
| [`MPCompat_LfsWork`](MPCompat_LfsWork/README.md) | `mpcompat.lfs.work` | [LFS] UI Rethemed - Work (`3835296643`) | Pure API v11 | Validates full 24-hour schedules, removal, undo and rescaling on the host. Previews pending edits locally. |

## Building from Source

Use the .NET 10 SDK. Shared RimWorld and Harmony paths live in [Directory.Build.props](Directory.Build.props). Override them on the command line if your Steam library is located elsewhere:

```powershell
dotnet build MPCompat_LfsCore/Source/MPCompat_LfsCore.csproj -c Release `
  -p:RimWorldDir="C:\Program Files (x86)\Steam\steamapps\common\RimWorld" `
  -p:HarmonyDll="C:\Program Files (x86)\Steam\steamapps\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll"
```

The C# projects use the v11 facade without a compile-time dependency on `ColonyTogether.Prototype.dll` or `0MultiplayerAPI.dll`. Each project references `lib/RimworldMultiplayer.Api.v11.dll` relatively (`..\..\lib\RimworldMultiplayer.Api.v11.dll`) and outputs directly into its mod's `Assemblies/` folder.

## Regression checks

| Evidence for this revision | Result | Limits |
| --- | --- | --- |
| Release build | 34 C# projects compiled without warnings or errors | The XML-only module needs an in-game load check. |
| Common probe | 50 direct, 10 indirect and 1 native action call checked | Payload and registration checks cannot establish network delivery. |
| Individual probes | Focused checks passed for Walk the World (73), Mana Odyssey (38 plus a startup refusal test), Spellbook (28), Spirits (17), Run and Gun (31) and Search and Destroy (28). | Simulated game operations cannot establish live combat, trade or save reliability. |
| Live multiplayer | Pending for the experimental changes | Use the [test checklist](THREE-COLONIES-TESTS.md) and record results per module. |

Run from the repository root with .NET 10. Set `RW_GAME` to the RimWorld installation and `RW_WS` to the Workshop content directory (app 294100). The probes load the installed 1.7 target assemblies and ColonyTogether, including the framework mods used by DMS.

```powershell
$env:RW_GAME = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
$env:RW_WS = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
dotnet build MPCompat.slnx -c Release --no-incremental
dotnet run --project tests/Probe.csproj -c Release
# Travel and casting probes
dotnet run --project MPCompat_ManaOdysseyOwnClocks/tests/Probe.csproj -c Release
dotnet run --project MPCompat_Spellbook/tests/Probe.csproj -c Release
dotnet run --project MPCompat_Spellbook/SpiritTests/SpiritProbe.csproj -c Release
dotnet run --project MPCompat_WalkTheWorld/tests/Probe.csproj -c Release
```

The common action validator checks the reflected RunAndGun request against CT's installed v1 action and the ordered pawn/boolean payload. It rejects a version change, a missing argument and reversed arguments. For the optional [Three Colonies diagnostics](THREE-COLONIES-TESTS.md#next-travel-and-ownership-tests), append `-- --three-colonies` to the common probe command. A passing run can still flag the original Walk the World party picker and Fortified's ambiguous hunt lookup. Set `RW_REPO` to the repository root when running the player preferences probe.

To run only the texture cases, append `-- --water` to the common probe command. For a custom Steam library, supply the same MSBuild overrides to each command as in the build example above.

The harness patches the multiplayer session checks in its own process. It covers registration contracts, target bindings, selected Harmony hooks, serialized payloads and simulated state transitions. After Workshop updates, inspect changed native methods before updating expected counts. These checks do not launch the game.

For live verification, start with a disposable world and matching builds on a dedicated host, a second colony and an observer. Compare a river at noon before and after changing maps, flood transitions and reconnect. Verify Achtung formation movement, Clean Room, Fight Fire, portal entry and saving during forced work. Verify future-hour work edits and removal across reload. Try a late drop reply and an obstructed landing. Check guest permissions and UI state again after a late join.

## License

Original contributions are available under the [MIT license](LICENSE). RimWorld, ColonyTogether, the API binary and third-party mods retain their respective licenses.
