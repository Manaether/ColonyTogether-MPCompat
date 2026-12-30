# [AE-MPCompat] - Visual Progression Framework

## Purpose

Experimental compatibility add-on for [Visual Progression Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3834891951) v1.8 on RimWorld 1.7 and ColonyTogether 0.63. Applies to Visual Progression Meals, Van's Hemogen Vials, Chemfuel, and other appearance lists that use the same framework.

This module does **not** make different historical styles stack together, alter recipes, change research thresholds, or replace host authority. Things retain the style assigned when made, and that style is part of native save data.

## Fixes implemented

- **Production markers per execution thread.** The installed framework's `MadeItemLookHook` uses global static `makingProducts`, `notFromABody`, `surgeryPatientFaction` and lazy implant cache. `JobProductLookHook.itemsBeingMade` is also process-global. Two ColonyTogether map workers can interleave these prefix/finalizer scopes and apply an unrelated product marker or patient faction to another worker's item. The add-on redirects all 17 reviewed marker-consumer methods to equivalent thread-static fields. It preserves the upstream nesting/finalizer logic and native job classification. Previously generated Harmony wrappers are re-emitted without modifying their original game instructions; wrappers installed later by the framework's job scan also use the isolated fields.
- **Optional scoped technology bridge.** ColonyTogether can use distinct faction instances sharing one `FactionDef`, so a raw `FactionDef.techLevel` is not a reliable colony age when separate research is on. If the companion MPCompat Tech Advancing module exposes `MPCompat_TechAdvancing.ScopedTech.EffectiveLevel(Faction)`, this module redirects the five reviewed raw reads in `CompProperties_AgeLook.LookFor(Faction)`, building placement preview and blueprint style assignment to that API. The actual age table, style selection, non-age/ideology style precedence and finished building code remain native. Without the companion, it preserves the original technology lookup and does not invent a separate tech state.
- **Local screen catalog.** `AgeTypeLooks.ApplyFor` modifies process-global definition labels, icon materials and cached icons. A guest-colony progress callback on the host must not switch the host's whole catalog. During a ColonyTogether session the add-on uses the CT screen colony's effective age and blocks map-worker/non-main-thread catalog updates. A lightweight once-per-second `Game.UpdatePlay postfix` refresh handles paused guest sessions and changes received from the host; VP's own stable-age guard avoids rebuilding unchanged art. If screen faction is not assigned yet, the previous catalog is retained.
- **Preserve native item data.** No new RPC, save component, item ownership mutation, speculative client restyling, or custom network serializer. A styleable thing still uses native `CompStyleable.styleDef` and Scribe. VP's `AllowStackWith` and `PostSplitOff`, carrying restrictions, and delivery pile filtering remain in place. CT's native pawn/job/building/map faction scopes remain authoritative.

## Installation

- RimWorld 1.7, Harmony, ColonyTogether (package `Rimworld.Multiplayer`), Visual Progression Framework (`groovy.visualprogression.framework`).
- Load `mpcompat.visualprogression` after ColonyTogether and the Visual Progression Framework. The optional `mpcompat.techadvancing` load-after is declared; that scoped Tech Advancing module must be available to get distinct technology-based styles for colonies sharing a faction def. The three texture/appearance extensions keep their own native dependencies.
- Use matching versions and identical compatibility DLLs on host and all guests. The compatibility module is separate from the Workshop originals; do not overwrite those.
- Shape guards check exact installed marker fields, consumers and read-site counts. Incompatible updated methods cause that hook group to be skipped or rolled back and logged. Production isolation, optional scoped lookup and catalog refresh are separate hook groups.

## Verified offline

Baseline: installed Visual Progression Framework 1.8, Workshop 3834891951, SHA-256 `BD5AD5AA43F54C60300315EED48F1BB080EB447B9195C8924A4A29C7B836C594`; ColonyTogether 0.63, Workshop 3825809806, prototype DLL SHA-256 `396BE306AB1F2A5188A7169F1C9A529BCF6001168E26394DB686D9188B96A673`.

Build: `dotnet build MPCompat_VisualProgression/Source/MPCompat_VisualProgression.csproj -c Release`.

Probe from repository root (or set `RW_GAME` and `RW_WS` to your own installation):

```powershell
$env:RW_GAME = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
$env:RW_WS = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
dotnet run --project MPCompat_VisualProgression/tests/Probe.csproj -c Release
```

45 offline assertions against installed actual DLLs:
- Reproduce the original cross-thread marker leak and verify independent worker scopes, nested finalizers, exception restoration, registered-before/after Harmony wrappers and dynamic job marks.
- Verify installed CT screen/worker binding and catalog age selection for single-player, host, guest, unbound and undefined colony cases.
- Instantiate two real factions sharing a def; reproduce incorrect native commodity and blueprint styles, then use an isolated fixture of the optional scoped-tech API. Verify correct original style rows and explicit non-age blueprint style precedence.
- Exercise actual VP `CompAgeLook` and vanilla `CompStyleable` for historical style assignment, mixed/same-style stacking, split inheritance, and real Verse Scribe round-trip in an isolated temporary file.

These tests do not start a game or create a live CT network session; the optional bridge fixture validates the API contract rather than the companion's actual persistence.

## Remaining live tests (required before campaign)

1. Two separate colonies at different technology levels, starting with tribal vs industrial. Compare new meals, hemogen and chemfuel style def and labels on host and guest, including production by guest.
2. Advance only one colony. Confirm it receives new UI catalog graphics and newly made item style; older stock and other colonies remain unchanged. Compare placement preview, blueprint and completed construction when an item/building look list supports them.
3. Transfer historical items between colonies; sell/buy, mix stockpiles, split, deliver, consume and refuel. Verify no false merge, no missing quantity and identical style/stack state host vs guest, after save/reconnect and late join.
4. Dedicated multithreading: produce styled items on two maps concurrently; verify no look marker leak, unexpected patient attribution or Unity thread errors. Compare to single-thread mode.
5. The framework's debug action that directly changes `FactionDef.techLevel` is not a multiplayer tech-advancement interface; do not use it to test colony-specific technology. Use actual research advances instead.

**Status:** experimental, offline contracts passed. No claim that CT's live style replication has been proven; no game configuration or saves changed during development.
