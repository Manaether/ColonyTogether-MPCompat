# ColonyTogether-MPCompat

Community compatibility fixes for **RimWorld 1.7** and **ColonyTogether 0.63** (`Rimworld.Multiplayer`, API v11). Pick the add-ons that match your mod list. Each `MPCompat_*` folder works as a local RimWorld mod alongside the original mod.

This project grew out of preparations for a three-player campaign where each colony follows a different progression path. A guest needs to issue orders from their own screen, two players sharing a colony need to see the same gameplay state, and a research unlock in one colony should stay there. The fixes here address specific cases where those expectations break.

**[Install a fix](#install-a-fix)** · [Browse 35 modules](#module-index) · [Review a fix for ColonyTogether](#upstream-review) · [Build and test](#building-from-source)

> **Experimental builds.** A passing probe checks a particular code path in isolation. Use a disposable world to verify host, guest, observer and reconnect behavior before trusting a campaign save. See the [multiplayer test checklist](THREE-COLONIES-TESTS.md).

## Install a fix

**Choose by symptom.** For a Sproutling that shows a circle but never heals, use [Mana Odyssey](MPCompat_ManaOdysseyOwnClocks/README.md). For missing groups or misplaced buttons, use [Spellbook](MPCompat_Spellbook/README.md). For a guest who cannot queue research, check [LFS Research](MPCompat_LfsResearch/README.md). [Tech Advancing](MPCompat_TechAdvancing/README.md) handles colony tech levels and costs separately.

**With RimWebSort**, close RimWorld and the dedicated server. Open **Multiplayer → Compat Fixes → Sources** and check `Manaether/ColonyTogether-MPCompat` on `main`. Refresh the catalog, select the fixes and review the destination and commit. **Install** copies files. **Install & enable** also changes the draft list. Save the list to apply it. Repeat on each machine and verify the same commit before restarting. A local change appears in this catalog only after publication.

**Manual installation**

1. Find the affected mod in the [index](#module-index). Read its linked README and `compat.json` for dependencies, covered actions and known gaps. For example, [LFS Work](MPCompat_LfsWork/README.md) handles pawn schedules. [LFS Player Preferences](MPCompat_LfsPlayerPreferences/README.md) handles personal presets.
2. Back up the host save, mod list and previous add-on folders. Close the game and dedicated server. Use the same repository revision and matching target mods on every machine.
3. Copy each selected **whole folder** into the local `RimWorld/Mods/` directory on the server and every client. For example, the file should end up at `Mods/MPCompat_WalkTheWorld/About/About.xml`. Keep the original Workshop files intact. The repository root is a collection of mods.
4. Enable each add-on after its dependencies, including Harmony, RimWorld, ColonyTogether and its target mod where applicable. LFS add-ons also need the original UI Rethemed Core. The [MPCompat Core add-on](MPCompat_LfsCore/README.md) handles local windows and hover cards. Some features have extra requirements, such as [LFS Work](MPCompat_LfsWork/README.md) for personal Work templates. Check the module README for exceptions such as the XML-only Robotics patch.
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

**Read the version and status together.** Each row uses the module version from `About/About.xml` and the scope from `compat.json` in this checkout. **Compatible** covers the listed behavior, **partial** has known gaps, **experimental** needs further multiplayer testing and **fix** identifies the XML repair. These labels describe individual features. They do not certify a whole modpack.

Network action versions are separate from mod versions. Achtung forced work, DMS lifter launches, renunciation and extradition, WH40k pod drops and LFS Work schedules use v2. Personal portrait reordering and Walk the World edge travel use v3. Mana Odyssey 1.2.1 uses CastSpell v3 for mages and Cast v2 / SetAuto v1 for summons.

The 34 C# add-ons include source and prebuilt assemblies. The remaining module is XML only. The API column flags dependencies on internal code that can change between builds. CT means ColonyTogether.

[Gameplay and travel](#gameplay-and-travel) · [Progression and research](#progression-and-research) · [LFS UI Rethemed](#lfs-ui-rethemed)

### Gameplay and travel

| Module and package ID | Version and scope | Target mod (Workshop) | API use | Behavior and limits |
| --- | --- | --- | --- | --- |
| [`MPCompat_Achtung`](MPCompat_Achtung/README.md)<br>`mpcompat.achtung` | 1.0.0 · partial | Achtung! (`730936602`) | Pure API v11 | Relays map-bound forced work, draft changes, thorough cleaning, firefighting and portal entry. Preserves forced-job state on reload. Movement uses ColonyTogether ordered jobs. |
| [`MPCompat_BulletSounds`](MPCompat_BulletSounds/README.md)<br>`mpcompat.bulletsounds` | 1.0.0 · experimental | Bullet Sounds (`3806470380`) | Optional native audio bridge | Source-context replay, local listener mix and duplicate suppression. |
| [`MPCompat_DeadManSwitch`](MPCompat_DeadManSwitch/README.md)<br>`mpcompat.deadmanswitch` | 1.0.2 · partial | The Dead Man's Switch (`3819799478`) | API v11 + CT quest ownership | Relays Lifter travel, permits, Exosuit and Fortified actions. Checks extradition ownership and skips factionless paint targets. Sanctions and hunts still share global state. |
| [`MPCompat_ManaOdysseyOwnClocks`](MPCompat_ManaOdysseyOwnClocks/README.md)<br>`mpcompat.manaodyssey.ownclocks` | 1.2.1 · partial | MANA ODYSSEY (`3846855664`) | API v11 + native CT handlers + optional clock bridge | Restores mage orders, held spells, visuals and auras on Mana Odyssey 1.0.5.1 with CT 0.63. Sends manual summon casts and auto-cast toggles to the host. Clamps mana and uses map clocks for regeneration and cooldowns. |
| [`MPCompat_RealisticWater`](MPCompat_RealisticWater/README.md)<br>`mpcompat.realisticwater` | 1.0.0 · partial | Realistic Water (`3836456822`) | Pure API v11 | Keeps rendering caches local and repairs missing or incorrectly sized client textures. Flow is optional outside rivers and floods. |
| [`MPCompat_RimCitiesQuestContext`](MPCompat_RimCitiesQuestContext/README.md)<br>`mpcompat.rimcities.questcontext` | 1.0.0 · experimental | RimCities (`1775170117`) | CT incident internals | Separates cached quest candidates by colony and selects an initial home map. City entry, rewards and quest expiry remain native. |
| [`MPCompat_RunAndGunFeedback`](MPCompat_RunAndGunFeedback/README.md)<br>`mpcompat.runandgun.feedback` | 1.0.0 · experimental | RunAndGun - Continued (`3562365100`) | API v11 + optional native bridge | Client-side pending feedback. Existing host action remains authoritative. |
| [`MPCompat_SearchAndDestroyFeedback`](MPCompat_SearchAndDestroyFeedback/README.md)<br>`mpcompat.searchanddestroy.feedback` | 1.0.0 · experimental | Search and Destroy (Continued) (`3232242247`) | API v11 + optional native bridge | Live lookup of cached pawn state, prompt authoritative publication, and single-selection visual echo. |
| [`MPCompat_Spellbook`](MPCompat_Spellbook/README.md)<br>`mpcompat.spellbook` | 1.2.0 · experimental | Spellbook (`3727983758`) | API v11 | Shares the layout for each controlled pawn and forwards nested button context. Handles Spirits Ethereal and Corporeal. Mana Odyssey casting has a separate add-on. |
| [`MPCompat_SynthriadaGeneFarm`](MPCompat_SynthriadaGeneFarm/README.md)<br>`mpcompat.synthriadagenefarm` | 1.0.0 · experimental | DMS - Synthriada (`3835512735`) | API v11 | Checks gene farm operations and material ownership on the host. UI and replication need live tests. |
| [`MPCompat_WH40k`](MPCompat_WH40k/README.md)<br>`mpcompat.wh40k` | 1.1.0 · partial | MIM - WH40k Core (`3092884094`) | API v11 | Relays pods, aircraft, crew, bills, paint and requisitions. Persists requisition cooldowns by ownership group. |
| [`MPCompat_WalkTheWorld`](MPCompat_WalkTheWorld/README.md)<br>`mpcompat.walktheworld` | 0.3.0 · experimental | Walk the World (`3546716725`) | API v11 + CT ownership | Guest edge travel, allied visits, visitor departures, NPC raids and caravan trade visits. Requires matching v3 actions. |

### Progression and research

| Module and package ID | Version and scope | Target mod (Workshop) | API use | Behavior and limits |
| --- | --- | --- | --- | --- |
| [`MPCompat_ProgressionAgriculture`](MPCompat_ProgressionAgriculture/README.md)<br>`mpcompat.progressionagriculture` | 1.0.0 · experimental | Progression: Agriculture (`3418017359`) | API v11 + optional ownership context | Per-colony-group crop unlocks, with server-saved seed progression. |
| [`MPCompat_ProgressionRoboticsQuests`](MPCompat_ProgressionRoboticsQuests/README.md)<br>`mpcompat.progressionrobotics.quests` | 1.0.0 · experimental | Progression: Robotics (`3736402055`) | CT research and incident internals | Routes delayed research quests to the owning colony when research is separate. Existing queued incidents keep their original ownership. |
| [`MPCompat_ProgressionRobotics`](MPCompat_ProgressionRobotics/README.md)<br>`mpcompat.progressionrobotics` | 1.0.0 · fix | Progression: Robotics (`3736402055`) | XML only | Adds the missing `FernySpacerStart` tag only if absent. Grants no research. |
| [`MPCompat_TechAdvancing`](MPCompat_TechAdvancing/README.md)<br>`mpcompat.techadvancing` | 1.0.0 · experimental | Tech Advancing (`735268789`) and optional Progression: Gravship (`3522893553`) | CT research internals | Tracks tech levels per colony with separate research. Scopes selected research costs and gravship gates. Other reads of the shared faction definition can still use its global level. |
| [`MPCompat_VisualProgression`](MPCompat_VisualProgression/README.md)<br>`mpcompat.visualprogression` | 1.0.0 · experimental | Visual Progression Framework (`3834891951`) | CT internals + optional Tech Advancing integration | Separates production markers by thread and artwork by colony while preserving native styles and stacking. |

### LFS UI Rethemed

| Module and package ID | Version and scope | Target mod (Workshop) | API use | Behavior and limits |
| --- | --- | --- | --- | --- |
| [`MPCompat_LfsAnimals`](MPCompat_LfsAnimals/README.md)<br>`mpcompat.lfs.animals` | 1.0.0 · compatible | LFS Animals (`3831602102`) | API v11 + optional `PolicyBridge.cs` | Registers `AnimalsHelp`, `AutoSlaughterWindow`, and `RenameWindow` as local windows and filters `FoodRestrictionDatabase.AllFoodRestrictions` per colony. |
| [`MPCompat_LfsAssign`](MPCompat_LfsAssign/README.md)<br>`mpcompat.lfs.assign` | 1.0.0 · compatible | LFS Assign (`3852278467`) | API v11 + optional `PolicyBridge.cs` | Registers `AssignHelp` as a local window and filters apparel, food, drug, and reading `PolicyKind.Policies` lists per colony. |
| [`MPCompat_LfsColonistCard`](MPCompat_LfsColonistCard/README.md)<br>`mpcompat.lfs.colonistcard` | 1.0.0 · compatible | LFS Colonist Card (`3828206639`) | API v11 + optional `PolicyBridge.cs` | Filters `PawnPolicies.All` (`Apparel`, `Food`, `Drugs`, `Reading`) per colony while keeping the selected pawn's current policy. |
| [`MPCompat_LfsColonistPortrait`](MPCompat_LfsColonistPortrait/README.md)<br>`mpcompat.lfs.colonistportrait` | 1.1.0 · compatible | LFS Colonist Portrait (`3847790828`) | Pure API v11 | Persists per-player portrait order and groups in the host save, registers local group editors, and relays group draft actions through host validation. |
| [`MPCompat_LfsCore`](MPCompat_LfsCore/README.md)<br>`mpcompat.lfs.core` | 1.0.0 · compatible | LFS Core (`3832843406`) | Pure API v11 | Keeps themed popup windows local and stabilizes hover cards when replicated objects refresh. Main tabs retain native multiplayer routing. |
| [`MPCompat_LfsFactions`](MPCompat_LfsFactions/README.md)<br>`mpcompat.lfs.factions` | 1.0.0 · partial | LFS Factions (`3832850311`) | Pure API v11 | Shows other player colonies in the faction list and relations view. Diplomacy actions retain their native routing. |
| [`MPCompat_LfsHistory`](MPCompat_LfsHistory/README.md)<br>`mpcompat.lfs.history` | 1.0.0 · partial | LFS History (`3830774158`) | API v11 + optional `HistoryBridge.cs` | Splits Statistics cards, Archive list, Graph/Milestone tales, Combat threats (with persisted map owners in `LfsHistoryColonyData`), and host `WorkRecord` ticking per colony. |
| [`MPCompat_LfsIdeology`](MPCompat_LfsIdeology/README.md)<br>`mpcompat.lfs.ideology` | 1.0.0 · partial | LFS Ideology (`3834172773`) | Pure API v11 | Keeps GridPicker local. Excludes other colonies’ maps from selected ideology queries, retaining neutral maps. Leaves the list intact when the local faction is unknown. |
| [`MPCompat_LfsInspectorTabs`](MPCompat_LfsInspectorTabs/README.md)<br>`mpcompat.lfs.inspectortabs` | 1.0.0 · compatible | LFS Inspector Tabs (`3825029855`) | API v11 + optional `PolicyBridge.cs` | Marks `HealthFolds` fields local, registers `GearCompareWindow` as local, relays partial `GearStrip` orders/items via a validated host action with `SendNow`, and filters `HealthTab.OpenFoodMenu` food policies per colony. |
| [`MPCompat_LfsMainBar`](MPCompat_LfsMainBar/README.md)<br>`mpcompat.lfs.mainbar` | 1.0.0 · compatible | LFS Main Bar (`3826865706`) | API v11 + optional `ClockSpeedBridge.cs` | Registers `ButtonColorPicker`, `IconPicker`, `ScenarioWindow`, and `SearchCard` as local, displays own-colony clock speed via `ColonyClockOwnSpeed.Speed()`, and transpiles `GenDate.DaysPassed` to `DaysPassedSinceSettle`. |
| [`MPCompat_LfsNotifications`](MPCompat_LfsNotifications/README.md)<br>`mpcompat.lfs.notifications` | 1.0.0 · partial | LFS Notifications (`3827650605`) | API v11 + optional `NotificationBridge.cs` | Filters Letters, Messages (when `messagesWithAlerts` is enabled), Alerts, and Calendar/Due Soon events per player before LFS priority-800 GUI patches. |
| [`MPCompat_LfsPlants`](MPCompat_LfsPlants/README.md)<br>`mpcompat.lfs.plants` | 1.0.0 · partial | LFS Plants (`3854696459`) | API v11 + internal ownership checks | Registers `PlantPicker` as local, opens it directly on clients, dispatches zone/thing plant changes through validated host actions, and updates `GetPlantDefToGrow` optimistically. |
| [`MPCompat_LfsPlayerPreferences`](MPCompat_LfsPlayerPreferences/README.md)<br>`mpcompat.lfs.playerpreferences` | 1.0.0 · experimental | LFS Architect (`3830054994`), Schedule (`3844746798`), Work (`3835296643`) | API v11 | Stores favorites, templates and pawn role assignments per player. Work templates and role assignments require MPCompat LFS Work. |
| [`MPCompat_LfsQuests`](MPCompat_LfsQuests/README.md)<br>`mpcompat.lfs.quests` | 1.0.0 · partial | LFS Quests (`3829391880`) | API v11 + optional `QuestBridge.cs` | Enables a themed "My colony" toggle by default, synchronized with `ColonyQuestOverview.OwnOnly`, filters tabs/counts via `ColonyQuestOverview.Visible`, appends affiliation tags, hides the stray vanilla checkbox, and guards dismiss/delete ownership. |
| [`MPCompat_LfsResearch`](MPCompat_LfsResearch/README.md)<br>`mpcompat.lfs.research` | 1.0.1 · compatible | LFS Research (`3856674104`) | API v11 + CT research and settlement data | Keeps each colony’s queue separate and sends all 13 queue actions to the host. Recovers a missing owner from CT’s saved research faction when no colony occupies slot zero. Checks settlement and research manager before changes. |
| [`MPCompat_LfsSaves`](MPCompat_LfsSaves/README.md)<br>`mpcompat.lfs.saves` | 1.0.0 · experimental | LFS Saves (`3853842975`) | API v11 + Harmony internals | Keeps CT in charge of multiplayer saves, autosaves and exit. Blocks LFS file operations during a session. Solo behavior is unchanged. |
| [`MPCompat_LfsWildlife`](MPCompat_LfsWildlife/README.md)<br>`mpcompat.lfs.wildlife` | 1.0.0 · partial | LFS Wildlife (`3828731834`) | API v11 + internal ownership checks | Routes Hunt/Tame toggles in `WildlifeActions.Mark` through a validated host action, renders optimistic state in `WildlifeData.Read`, and refreshes via `WildlifeData.SetDirty`. |
| [`MPCompat_LfsWork`](MPCompat_LfsWork/README.md)<br>`mpcompat.lfs.work` | 1.0.0 · partial | LFS Work (`3835296643`) | Pure API v11 | Validates full 24-hour schedules, removal, undo and rescaling on the host. Previews pending edits locally. |

## Building from Source

Use the .NET 10 SDK. Shared RimWorld and Harmony paths live in [Directory.Build.props](Directory.Build.props). Override them on the command line if your Steam library is located elsewhere:

```powershell
dotnet build MPCompat_LfsCore/Source/MPCompat_LfsCore.csproj -c Release `
  -p:RimWorldDir="C:\Program Files (x86)\Steam\steamapps\common\RimWorld" `
  -p:HarmonyDll="C:\Program Files (x86)\Steam\steamapps\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll"
```

The C# add-ons use the v11 facade without a compile-time dependency on `ColonyTogether.Prototype.dll` or `0MultiplayerAPI.dll`. Each project references `lib/RimworldMultiplayer.Api.v11.dll` relatively (`..\..\lib\RimworldMultiplayer.Api.v11.dll`) and outputs directly into its mod's `Assemblies/` folder.

## Regression checks

The offline pass for this checkout built all 34 C# add-ons without warnings or errors. The shared probe checked 50 direct, 10 indirect and 1 native action call. All 17 focused projects passed, including 53 Mana Odyssey checks, 18 LFS Research checks and 73 Walk the World checks. Both Mana Odyssey registration failure tests also passed. RimCities and Tech Advancing used [temporary copies of their Workshop DLLs](#workshop-only-test-setup).

These tests exercise installed code in isolated processes with simulated game state and transport. They do not start a multiplayer session. The [live checklist](THREE-COLONIES-TESTS.md) covers guest permissions, gameplay effects, save/load and reconnect. Verify the [XML-only Robotics fix](MPCompat_ProgressionRobotics/README.md) at game startup.

### Run the checks

Use a disposable checkout. A Release build writes into each add-on’s `Assemblies` directory. From the repository root, set the paths and build before running the probes. The shared tests need the target assemblies, including the DMS frameworks. Each focused probe needs the mods listed in its own guide.

```powershell
$env:RW_GAME = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
$env:RW_WS = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
$env:RW_REPO = (Get-Location).Path
$paths = @("-p:RimWorldDir=$env:RW_GAME", "-p:HarmonyDll=$env:RW_WS/2009463077/1.7/Assemblies/0Harmony.dll")
dotnet build MPCompat.slnx -c Release --no-incremental @paths
dotnet run --project tests/Probe.csproj -c Release @paths
```

These focused commands exercise mage and summon casting, the two rollback paths, and research on a server with no colony in player slot zero.

```powershell
$mana = 'MPCompat_ManaOdysseyOwnClocks/tests/Probe.csproj'
dotnet run --project $mana -c Release @paths
dotnet run --project $mana -c Release @paths -- --refuse-visuals
dotnet run --project $mana -c Release @paths -- --refuse-summons
dotnet run --project MPCompat_LfsResearch/tests/Probe.csproj -c Release @paths
```

For a full pass, this PowerShell loop on Windows runs 15 focused projects, including the two standard runs above and Spellbook’s separate Spirits probe. RimCities and Tech Advancing have their own setup below.

```powershell
Get-ChildItem 'MPCompat_*/*Tests/*Probe.csproj' -File |
    Where-Object { $_.Directory.Parent.Name -notin 'MPCompat_RimCitiesQuestContext', 'MPCompat_TechAdvancing' } |
    ForEach-Object {
        dotnet run --project $_.FullName -c Release @paths
        if ($LASTEXITCODE) { throw "Probe failed in $($_.FullName)" }
    }
```

### Workshop-only test setup

The [RimCities](MPCompat_RimCitiesQuestContext/README.md) and [Tech Advancing](MPCompat_TechAdvancing/README.md) probes expect specific subdirectories under `RW_GAME/Mods`. If you subscribe through Steam, run this from the same PowerShell session after the shared build. It copies two DLLs into a fresh temporary directory and restores `RW_GAME` afterward. The game’s Mods folder stays unchanged. Tech Advancing’s probe also loads Progression: Gravship (`3522893553`, 1.6 assembly) even when that integration is disabled in game.

```powershell
$game = $env:RW_GAME
$fixture = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
try {
    foreach ($pair in @('1775170117/RimCities', '735268789/TechAdvancing')) {
        $id, $name = $pair.Split('/')
        $dest = Join-Path $fixture "Mods/${name}_$id/1.7/Assemblies"
        [void][IO.Directory]::CreateDirectory($dest)
        Copy-Item -LiteralPath "$env:RW_WS/$id/1.7/Assemblies/$name.dll" -Destination $dest -ErrorAction Stop
    }
    Write-Output "Temporary test files in $fixture"
    $env:RW_GAME = $fixture
    foreach ($mod in 'RimCitiesQuestContext', 'TechAdvancing') {
        dotnet run --project "MPCompat_$mod/tests/Probe.csproj" -c Release "-p:RimWorldDir=$game" "-p:HarmonyDll=$env:RW_WS/2009463077/1.7/Assemblies/0Harmony.dll"
        if ($LASTEXITCODE) { throw "$mod probe failed" }
    }
} finally {
    $env:RW_GAME = $game
}
```

### Additional checks

The common action validator checks the reflected RunAndGun request against CT's installed v1 action and the ordered pawn/boolean payload. It rejects a version change, a missing argument and reversed arguments. For the optional [Three Colonies diagnostics](THREE-COLONIES-TESTS.md#next-travel-and-ownership-tests), append `-- --three-colonies` to the common probe command. A passing run can still flag the original Walk the World party picker and Fortified's ambiguous hunt lookup.

To run only the texture cases, append `-- --water` to the common probe command.

For live verification, start with a disposable world and matching builds on a dedicated host, a second colony and an observer. Compare a river at noon before and after changing maps, flood transitions and reconnect. Verify Achtung formation movement, Clean Room, Fight Fire, portal entry and saving during forced work. Verify future-hour work edits and removal across reload. Try a late drop reply and an obstructed landing. Check guest permissions and UI state again after a late join.

## License

Original contributions are available under the [MIT license](LICENSE). RimWorld, ColonyTogether, the API binary and third-party mods retain their respective licenses.
