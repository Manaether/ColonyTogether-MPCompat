# ColonyTogether-MPCompat

Standalone RimWorld **1.7** multiplayer compatibility add-ons for **ColonyTogether** (`Rimworld.Multiplayer`, using `RimworldMultiplayer.Api` v11).

Each `MPCompat_*` folder is an independent, drop-in mod containing both its prebuilt `Assemblies/*.dll` and sanitized `Source/`. None of these mods take a compile-time dependency on `ColonyTogether.Prototype.dll` or `0MultiplayerAPI.dll`.

## Included Mods (18)

| Mod Folder | `packageId` | Target Mod (Workshop) | API Mode | Summary |
| --- | --- | --- | --- | --- |
| `MPCompat_Achtung` | `mpcompat.achtung` | Achtung! (`730936602`) | Pure API v11 | Routes forced-work lightning-bolt orders and radius drags through a validated host action with `ControlRefusal`, `ColonyScope`, deterministic host target expansion/contraction, `SendNow`, and client replica refresh. |
| `MPCompat_LfsAnimals` | `mpcompat.lfs.animals` | [LFS] UI Rethemed - Animals (`3831602102`) | API v11 + optional `PolicyBridge.cs` | Registers `AnimalsHelp`, `AutoSlaughterWindow`, and `RenameWindow` as local windows and filters `FoodRestrictionDatabase.AllFoodRestrictions` per colony. |
| `MPCompat_LfsAssign` | `mpcompat.lfs.assign` | [LFS] UI Rethemed - Assign (`3852278467`) | API v11 + optional `PolicyBridge.cs` | Registers `AssignHelp` as a local window and filters apparel, food, drug, and reading `PolicyKind.Policies` lists per colony. |
| `MPCompat_LfsColonistCard` | `mpcompat.lfs.colonistcard` | [LFS] UI Rethemed - Colonist Card (`3828206639`) | API v11 + optional `PolicyBridge.cs` | Filters `PawnPolicies.All` (`Apparel`, `Food`, `Drugs`, `Reading`) per colony while keeping the selected pawn's current policy. |
| `MPCompat_LfsColonistPortrait` | `mpcompat.lfs.colonistportrait` | [LFS] UI Rethemed - Colonist Portrait (`3847790828`) | Pure API v11 | Marks `ColonistGroups` instance fields local via `RegisterLocalField`, registers `GroupNameWindow`/`GroupIconPicker` as local, and relays group Draft All / Undraft All via a validated host action. |
| `MPCompat_LfsCore` | `mpcompat.lfs.core` | [LFS] UI Rethemed - Core (`3832843406`) | Pure API v11 | Registers all concrete non-`MainTabWindow` `Window`/`ThemedPopup` subclasses across loaded `UIRethemed*` assemblies as local windows, preventing `ChoiceMenu.Draw` crashes from `GenericWindowMirror`. |
| `MPCompat_LfsFactions` | `mpcompat.lfs.factions` | [LFS] UI Rethemed - Factions (`3832850311`) | Pure API v11 | Transpiles `Faction.IsPlayer` checks in `FactionData`, `FactionList`, and `FactionsTab` to compare against `Faction.OfPlayerSilentFail` so other players' colonies stay visible. |
| `MPCompat_LfsHistory` | `mpcompat.lfs.history` | [LFS] UI Rethemed - History (`3830774158`) | API v11 + optional `HistoryBridge.cs` | Splits Statistics cards, Archive list, Graph/Milestone tales, Combat threats (with persisted map owners in `LfsHistoryColonyData`), and host `WorkRecord` ticking per colony. |
| `MPCompat_LfsIdeology` | `mpcompat.lfs.ideology` | [LFS] UI Rethemed - Ideology (`3834172773`) | Pure API v11 | Registers `GridPicker` as a local window and transpiles `Find.Maps` in `IdeoData` (`Places`, `Styles`, `Rituals`, `AnytimeTarget`) to exclude other players' colony maps. |
| `MPCompat_LfsInspectorTabs` | `mpcompat.lfs.inspectortabs` | [LFS] UI Rethemed - Inspector Tabs (`3825029855`) | API v11 + optional `PolicyBridge.cs` | Marks `HealthFolds` fields local, registers `GearCompareWindow` as local, relays partial `GearStrip` orders/items via a validated host action with `SendNow`, and filters `HealthTab.OpenFoodMenu` food policies per colony. |
| `MPCompat_LfsMainBar` | `mpcompat.lfs.mainbar` | [LFS] UI Rethemed - Main Bar (`3826865706`) | API v11 + optional `ClockSpeedBridge.cs` | Registers `ButtonColorPicker`, `IconPicker`, `ScenarioWindow`, and `SearchCard` as local, displays own-colony clock speed via `ColonyClockOwnSpeed.Speed()`, and transpiles `GenDate.DaysPassed` to `DaysPassedSinceSettle`. |
| `MPCompat_LfsNotifications` | `mpcompat.lfs.notifications` | [LFS] UI Rethemed - Notifications (`3827650605`) | API v11 + optional `NotificationBridge.cs` | Filters Letters, Messages (when `messagesWithAlerts` is enabled), Alerts, and Calendar/Due Soon events per player before LFS priority-800 GUI patches. |
| `MPCompat_LfsPlants` | `mpcompat.lfs.plants` | [LFS] UI Rethemed - Plants (`3854696459`) | Pure API v11 | Registers `PlantPicker` as local, opens it directly on clients, dispatches zone/thing plant changes through validated host actions, and updates `GetPlantDefToGrow` optimistically. |
| `MPCompat_LfsQuests` | `mpcompat.lfs.quests` | [LFS] UI Rethemed - Quests (`3829391880`) | API v11 + optional `QuestBridge.cs` | Adds a themed "My colony" toggle synchronized with `ColonyQuestOverview.OwnOnly`, filters tabs/counts via `ColonyQuestOverview.Visible`, appends affiliation tags, hides the stray vanilla checkbox, and guards dismiss/delete ownership. |
| `MPCompat_LfsResearch` | `mpcompat.lfs.research` | [LFS] UI Rethemed - Research (`3856674104`) | Pure API v11 | Fixes `MultiplayerCompat.Active` pause gating, registers 6 research popup windows as local, isolates `ResearchQueue` per colony (`LfsResearchColonyQueues`), scopes host ticks, and relays all 13 `QueueActions` via a validated `ColonyScope` host action. |
| `MPCompat_LfsWildlife` | `mpcompat.lfs.wildlife` | [LFS] UI Rethemed - Wildlife (`3828731834`) | Pure API v11 | Routes Hunt/Tame toggles in `WildlifeActions.Mark` through a validated host action, renders optimistic state in `WildlifeData.Read`, and refreshes via `WildlifeData.SetDirty`. |
| `MPCompat_LfsWork` | `mpcompat.lfs.work` | [LFS] UI Rethemed - Work (`3835296643`) | Pure API v11 | Routes priority writes (`Hours.Write`, `Hours.WriteDay`, `Hours.Restore`, `Priorities.Rescale`) through a validated host action with optimistic client display, and keeps `WorkTemplate.MadeFrom` local. |
| `MPCompat_ManaOdysseyOwnClocks` | `mpcompat.manaodyssey.ownclocks` | MANA ODYSSEY (`3846855664`) | API v11 + optional `ClockBridge.cs` | Clamps `CompManaCast` mana to `[0, MaxMana]` with non-negative elapsed ticks, repairs negative saved mana on host/SP load, and resolves per-map `OwnClocks` ticks for mana and cooldowns. |

## Installation (Drop-in)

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

## License

[MIT](LICENSE)
