# [MPCompat] RimCities – Colony Quest Context

**Target:** [RimCities](https://steamcommunity.com/sharedfiles/filedetails/?id=1775170117), 1.7 assembly.
**Package:** `mpcompat.rimcities.questcontext`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`), API v11.
**Status:** experimental; only the initial incident candidate/home selection is covered.

## Fixes

- The native `Cities.IncidentWorker_Cached.UpdateCache` uses only the world object and game tick as its cache key. RimCities' quest worker keeps a single `quest` candidate, while ColonyTogether may check several colony contexts at the same tick. The compatibility patch invalidates the native cache and candidate when world, owning faction or chosen home map changes. Already-started quest objects in the native world tracker are not edited.
- The quest candidate receives the home map from the native incident context. For world-targeted incidents, choose an eligible map of the acting colony, not the current camera map or a global population count. A shared map is permitted only when explicitly selected by ColonyTogether's scoped incident context.
- Refuse client-side incident generation and candidates without a safe home or any capable colonist. Preserve native quest-specific requirements. Serialize evaluation on the definition singleton, restore the scope on exceptions and retry the native cache on failure. Singleplayer is unchanged.
- The existing `Cities.Quest.home` remains the native saved map reference; no duplicated quest tracker, new persistent IDs or destructive migration are introduced.

## Installation

Copy the module directory to RimWorld/Mods on host and all clients, using identical DLLs and enable after Harmony, RimCities, and ColonyTogether. Do not mix builds.

## Validation

The probe expects `RW_GAME/Mods/RimCities_1775170117/1.7/Assemblies/RimCities.dll`. For a Steam subscription without a local copy, use the [Workshop-only test setup](../README.md#workshop-only-test-setup). With the expected local folder, run these commands from the repository root.

```powershell
$env:RW_GAME = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
$env:RW_WS = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
dotnet build MPCompat_RimCitiesQuestContext/Source/MPCompat_RimCitiesQuestContext.csproj -c Release -p:RimWorldDir="$env:RW_GAME" -p:HarmonyDll="$env:RW_WS\2009463077\1.7\Assemblies\0Harmony.dll"
dotnet run --project MPCompat_RimCitiesQuestContext/tests/Probe.csproj -c Release -p:RimWorldDir="$env:RW_GAME" -p:HarmonyDll="$env:RW_WS\2009463077\1.7\Assemblies\0Harmony.dll"
```

All 19 checks passed, including an actual native cache-method reproduction with two colony contexts in one tick, exact private binding resolution against the installed RimCities and ColonyTogether assemblies, candidate segregation, world/map selection, shared-map scope, guest refusal, retry/cleanup after an exception, new-world reset and singleplayer preservation. Quest generation itself is represented by a probe stub; the real incident parts, networking and combat are not run.

### Live tests still needed

1. Run separate disposable colonies, including one shared map, each with enough colonists. Trigger RimCities quests for both, preferably on the same tick. Verify each offer's owner, actual quest target and home.
2. Enter each city as its designated visitor, save/reconnect, complete/cancel/expire the quest; verify rewards, diplomacy, notices and map owner. Repeat with independent colony clocks and abandoned original home.
3. Native CT already patches `LongEventHandler.QueueLongEvent(Action, string, bool, Action<Exception>, bool, bool, Action)` to retain colony scope (the exact RimCities entry closure overload), and provides a generic world-command relay. No duplicate entry RPC is added.
4. Existing RimCities quest lifecycle, ownership of reward effects, abandoned-home reassignment, world timer expiry and UI filtering remain unmodified. They require a separate validated fix if live tests show problems.

See `TRAVEL-AUDIT.md` for nearby travel and warrant findings.


