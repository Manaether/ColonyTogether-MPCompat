# ColonyTogether-MPCompat

Standalone RimWorld **1.7** multiplayer compatibility add-ons for **ColonyTogether** (`Rimworld.Multiplayer`, using `RimworldMultiplayer.Api` v11).

Each `MPCompat_*` folder is an independent, drop-in mod with prebuilt binaries and source where applicable, or an XML-only patch. None of these mods take a compile-time dependency on `ColonyTogether.Prototype.dll` or `0MultiplayerAPI.dll`.

## Included Mods (28)

| Mod Folder | `packageId` | Target Mod (Workshop) | API Mode | Summary |
| --- | --- | --- | --- | --- |
| `MPCompat_Achtung` | `mpcompat.achtung` | Achtung! (`730936602`) | Pure API v11 | Relays map-bound forced work, draft changes, thorough cleaning, firefighting and portal entry. Preserves forced-job state on reload. Movement uses ColonyTogether ordered jobs. |
| `MPCompat_LfsAnimals` | `mpcompat.lfs.animals` | [LFS] UI Rethemed - Animals (`3831602102`) | API v11 + optional `PolicyBridge.cs` | Registers `AnimalsHelp`, `AutoSlaughterWindow`, and `RenameWindow` as local windows and filters `FoodRestrictionDatabase.AllFoodRestrictions` per colony. |
| `MPCompat_LfsAssign` | `mpcompat.lfs.assign` | [LFS] UI Rethemed - Assign (`3852278467`) | API v11 + optional `PolicyBridge.cs` | Registers `AssignHelp` as a local window and filters apparel, food, drug, and reading `PolicyKind.Policies` lists per colony. |
| `MPCompat_LfsColonistCard` | `mpcompat.lfs.colonistcard` | [LFS] UI Rethemed - Colonist Card (`3828206639`) | API v11 + optional `PolicyBridge.cs` | Filters `PawnPolicies.All` (`Apparel`, `Food`, `Drugs`, `Reading`) per colony while keeping the selected pawn's current policy. |
| `MPCompat_LfsColonistPortrait` | `mpcompat.lfs.colonistportrait` | [LFS] UI Rethemed - Colonist Portrait (`3847790828`) | Pure API v11 | Persists per-player portrait order and groups in the host save, registers local group editors, and relays group draft actions through host validation. |
| `MPCompat_LfsCore` | `mpcompat.lfs.core` | [LFS] UI Rethemed - Core (`3832843406`) | Pure API v11 | Registers all concrete non-`MainTabWindow` `Window`/`ThemedPopup` subclasses across loaded `UIRethemed*` assemblies as local windows, preventing `ChoiceMenu.Draw` crashes from `GenericWindowMirror`. |
| `MPCompat_LfsFactions` | `mpcompat.lfs.factions` | [LFS] UI Rethemed - Factions (`3832850311`) | Pure API v11 | Transpiles `Faction.IsPlayer` checks in `FactionData`, `FactionList`, and `FactionsTab` to compare against `Faction.OfPlayerSilentFail` so other players' colonies stay visible. |
| `MPCompat_LfsHistory` | `mpcompat.lfs.history` | [LFS] UI Rethemed - History (`3830774158`) | API v11 + optional `HistoryBridge.cs` | Splits Statistics cards, Archive list, Graph/Milestone tales, Combat threats (with persisted map owners in `LfsHistoryColonyData`), and host `WorkRecord` ticking per colony. |
| `MPCompat_LfsIdeology` | `mpcompat.lfs.ideology` | [LFS] UI Rethemed - Ideology (`3834172773`) | Pure API v11 | Registers `GridPicker` as a local window and transpiles `Find.Maps` in `IdeoData` (`Places`, `Styles`, `Rituals`, `AnytimeTarget`) to exclude other players' colony maps. |
| `MPCompat_LfsInspectorTabs` | `mpcompat.lfs.inspectortabs` | [LFS] UI Rethemed - Inspector Tabs (`3825029855`) | API v11 + optional `PolicyBridge.cs` | Marks `HealthFolds` fields local, registers `GearCompareWindow` as local, relays partial `GearStrip` orders/items via a validated host action with `SendNow`, and filters `HealthTab.OpenFoodMenu` food policies per colony. |
| `MPCompat_LfsMainBar` | `mpcompat.lfs.mainbar` | [LFS] UI Rethemed - Main Bar (`3826865706`) | API v11 + optional `ClockSpeedBridge.cs` | Registers `ButtonColorPicker`, `IconPicker`, `ScenarioWindow`, and `SearchCard` as local, displays own-colony clock speed via `ColonyClockOwnSpeed.Speed()`, and transpiles `GenDate.DaysPassed` to `DaysPassedSinceSettle`. |
| `MPCompat_LfsNotifications` | `mpcompat.lfs.notifications` | [LFS] UI Rethemed - Notifications (`3827650605`) | API v11 + optional `NotificationBridge.cs` | Filters Letters, Messages (when `messagesWithAlerts` is enabled), Alerts, and Calendar/Due Soon events per player before LFS priority-800 GUI patches. |
| `MPCompat_LfsPlants` | `mpcompat.lfs.plants` | [LFS] UI Rethemed - Plants (`3854696459`) | API v11 + internal ownership checks | Registers `PlantPicker` as local, opens it directly on clients, dispatches zone/thing plant changes through validated host actions, and updates `GetPlantDefToGrow` optimistically. |
| `MPCompat_LfsQuests` | `mpcompat.lfs.quests` | [LFS] UI Rethemed - Quests (`3829391880`) | API v11 + optional `QuestBridge.cs` | Enables a themed "My colony" toggle by default, synchronized with `ColonyQuestOverview.OwnOnly`, filters tabs/counts via `ColonyQuestOverview.Visible`, appends affiliation tags, hides the stray vanilla checkbox, and guards dismiss/delete ownership. |
| `MPCompat_LfsResearch` | `mpcompat.lfs.research` | [LFS] UI Rethemed - Research (`3856674104`) | API v11 + internal host and cheat checks | Fixes `MultiplayerCompat.Active` pause gating, registers 6 research popup windows as local, isolates `ResearchQueue` per colony (`LfsResearchColonyQueues`), scopes host ticks, and relays all 13 `QueueActions` via a validated `ColonyScope` host action. |
| `MPCompat_LfsWildlife` | `mpcompat.lfs.wildlife` | [LFS] UI Rethemed - Wildlife (`3828731834`) | API v11 + internal ownership checks | Routes Hunt/Tame toggles in `WildlifeActions.Mark` through a validated host action, renders optimistic state in `WildlifeData.Read`, and refreshes via `WildlifeData.SetDirty`. |
| `MPCompat_LfsWork` | `mpcompat.lfs.work` | [LFS] UI Rethemed - Work (`3835296643`) | Pure API v11 | Validates full 24-hour schedules, removal, undo and rescaling on the host. Previews pending edits locally. |
| `MPCompat_ManaOdysseyOwnClocks` | `mpcompat.manaodyssey.ownclocks` | MANA ODYSSEY (`3846855664`) | API v11 + optional `ClockBridge.cs` | Clamps `CompManaCast` mana to `[0, MaxMana]` with non-negative elapsed ticks, repairs negative saved mana on host/SP load, and resolves per-map `OwnClocks` ticks for mana and cooldowns. |
| `MPCompat_RealisticWater` | `mpcompat.realisticwater` | Realistic Water (`3836456822`) | Pure API v11 | Keeps rendering caches local and repairs missing or incorrectly sized client textures. Flow is optional outside rivers and floods. |
| `MPCompat_DeadManSwitch` | `mpcompat.deadmanswitch` | The Dead Man's Switch (`3819799478`) | API v11 | Relays lifters, permits, Exosuit and Fortified actions and scopes faction-sensitive spawns. |
| `MPCompat_WH40k` | `mpcompat.wh40k` | MIM - WH40k Core (`3092884094`) | API v11 | Binds pod targeting to a single drop and relays ground and in-flight aircraft missions, crew, bills, paint and requisitions. |
| `MPCompat_LfsPlayerPreferences` | `mpcompat.lfs.playerpreferences` | LFS Architect, Schedule, Work | API v11 | Experimental player-keyed server save/restore for favorites, schedule/work presets and work role labels; validated explicit schedule application. |
| `MPCompat_ProgressionAgriculture` | `mpcompat.progressionagriculture` | Progression: Agriculture (`3418017359`) | API v11 + optional ownership context | Experimental per-colony-group crop unlocks, with server-saved seed progression. |
| `MPCompat_ProgressionRobotics` | `mpcompat.progressionrobotics` | Progression: Robotics (`3736402055`) | XML only | Conditional missing FernySpacerStart tag; no automatic research grants. |
| `MPCompat_Spellbook` | `mpcompat.spellbook` | Spellbook (`3727983758`) | API v11 | Experimental shared per-pawn groups, ordering, visibility, save/restore and nested gizmo owner routing; live verification required. |
| `MPCompat_RunAndGunFeedback` | `mpcompat.runandgun.feedback` | RunAndGun - Continued (3562365100) | API v11 + optional native bridge | Experimental client-side pending feedback; existing host action remains authoritative. |
| `MPCompat_BulletSounds` | `mpcompat.bulletsounds` | Bullet Sounds (3806470380) | Optional native audio bridge | Experimental source-context replay, local listener mix and duplicate suppression. |
| `MPCompat_SearchAndDestroyFeedback` | `mpcompat.searchanddestroy.feedback` | Search and Destroy (Continued) (3232242247) | API v11 + optional native bridge | Experimental live lookup of cached pawn state, prompt authoritative publication, and single-selection visual echo. |

See [Three Colonies verification checklist](THREE-COLONIES-TESTS.md) for the offline-verified and outstanding live checks.


## Installation (Drop-in)

Use matching builds on every machine. Achtung forced work, DMS lifter launches and renunciation, WH40k pod drops and LFS Work schedules use version 2. Personal portrait reordering uses version 3. Update the host and all clients together.

1. Copy the desired `MPCompat_*` folder(s) into your RimWorld `Mods/` directory on **both the server/host and all clients**.
2. Enable them in your load order **after**:
   - `brrainz.harmony`
   - `Ludeon.RimWorld`
   - `Rimworld.Multiplayer`
   - Each add-on's target mod (and `LazyFridayStudio.UIRethemed.Core` for LFS mods).

> Note: Each mod ships with its own `compat.json` metadata describing what is covered and any remaining limitations (e.g., optional runtime reflection bridges where `RimworldMultiplayer.Api` v11 does not yet expose a public query API).

## Building from Source

Shared RimWorld and Harmony paths live in `Directory.Build.props`. Override them on the command line if your Steam library is located elsewhere:

```powershell
dotnet build MPCompat_LfsCore/Source/MPCompat_LfsCore.csproj -c Release `
  -p:RimWorldDir="C:\Program Files (x86)\Steam\steamapps\common\RimWorld" `
  -p:HarmonyDll="C:\Program Files (x86)\Steam\steamapps\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll"
```

Each project references `lib/RimworldMultiplayer.Api.v11.dll` relatively (`..\..\lib\RimworldMultiplayer.Api.v11.dll`) and outputs directly into its mod's `Assemblies/` folder.

## Regression checks

Run from the repository root with .NET 10. Set `RW_GAME` to the RimWorld installation and `RW_WS` to its Steam Workshop content directory (app 294100). The probes load the installed 1.7 target assemblies and ColonyTogether, including the framework mods used by DMS.

```powershell
dotnet build MPCompat.slnx -c Release --no-incremental
dotnet run --project tests -c Release
```

To run only the texture cases, append `-- --water` to the second command. For a custom Steam library, supply the same MSBuild overrides to both commands as in the build example above.

The harness patches the multiplayer session checks in its own process. It covers registration contracts, target bindings, selected Harmony hooks, serialized payloads and simulated state transitions. After Workshop updates, inspect changed native methods before updating expected counts. These checks do not launch the game.

For live verification, use a copied save and matching builds on a dedicated host, a second colony and an observer. Compare a river at noon before and after changing maps, flood transitions and reconnect. Verify Achtung formation movement, Clean Room, Fight Fire, portal entry and saving during forced work. Verify future-hour work edits and removal across reload. Try a late drop reply and an obstructed landing. Check guest permissions and UI state again after a late join.

## License

[MIT](LICENSE)
