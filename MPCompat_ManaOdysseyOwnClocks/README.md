# [AE-MPCompat] - MANA ODYSSEY

**Target:** [MANA ODYSSEY](https://steamcommunity.com/sharedfiles/filedetails/?id=3846855664).
**Package:** `mpcompat.manaodyssey.ownclocks`
**Platform:** RimWorld 1.7, Harmony, ColonyTogether (`Rimworld.Multiplayer`) 0.63 and 0.64, bundled API v11 facade.
**Scope:** partial (see [compat.json](compat.json)).

## ColonyTogether 0.64 support in 1.5.0

ColonyTogether 0.64 installs its own Mana Odyssey 1.0.5.1 casting, summons, held spells and visuals. The binding repair below applies only to the reviewed 0.63 build. On 0.64, allied care requires the reviewed core and spell module, an accepted cast action and exactly one official order sender. Both colonies must explicitly grant Care even while ColonyTogether is explaining a denied order. Host validation, PvP restrictions, clock transfers, SmartAutoCast and LFS controls remain active on the reviewed builds.

Run the Mana probe with `--refuse-native` on 0.64 to simulate rejected cast registration. The legacy visual and summon registration failure probes apply only to 0.63. Offline probes use simulated transport. Confirm casts, permissions and reconnection with two colonies in game.

## SmartAutoCast support in 1.4.0

Install [SmartAutoCast for MANA ODYSSEY](https://steamcommunity.com/sharedfiles/filedetails/?id=3856532344) 1.1.13 on every seat if you want these rules. Disable the retired Aetherion Colony Autocast module. Use the same mod versions and order on the host and guests, then load OwnClocks after SmartAutoCast. Look for “SmartAutoCast 1.1.13 host controls and faction scopes enabled” at startup. If registration fails or the builds change, disable SmartAutoCast for multiplayer until verified.

| Mage control | Full-size and compact LFS spell buttons |
| --- | --- |
| Right-click | Switch combat AUTO on or off. |
| Shift + right-click | Switch PEACE on or off independently for supported spells. |
| Ctrl + right-click | Open the LFS arrangement menu. |
| Left-click | Cast normally. |

CT authenticates the player making a change. The host checks control, colony owner, map, spell source and eligibility. Requests specify the desired setting so retries are safe. The guest waits for the host response. SmartAutoCast stores PEACE in a separate table, so visible guest mages also refresh both lists at most once per eight seconds per mage. A controller changing the same preference concurrently can already have applied the requested setting. Only the original mods save these lists.

The host evaluates combat and peaceful automation in the caster's faction context. AI checks direct player targets and rechecks deferred treatment. A visiting mage can help their own party. Automatic farming, mining and repairs are withheld on another player's home map. Manual allied care still uses the mutual grants below. Smart's decision timers use the acting pawn's map clock. A slower colony no longer looks like a save rewind to Smart's global timer reset. Pending decisions are temporary and can be dropped on reload.

**Offline checks** run with the game, Workshop and optional Aetherion paths described below. Add `--smart --clusters --isolation` to the Mana probe for both Aetherion modules and real LFS button dispatch. Use `--smart --clusters` without Aetherion, `--smart` without LFS or `--smart --refuse-smart` for a failed registration. The harness simulates transport, the roster, permissions and drawing. It exercises the installed SmartAutoCast handlers and checks that CT can encode the action.

**Live checks still needed** with separate factions

1. On each seat, toggle AUTO and PEACE separately for two mages with the same spell. Try the normal bar and an open cluster. Verify the markers again after reconnect and save/reload.
2. Visit the other colony. Try allied and unowned targets, manual Care and a queued heal canceled by disabling PEACE. Compare equipment, mana, work interruptions and cooldowns on both screens.
3. Run colonies at different speeds, then transfer a mage. Inspect area effects, neutral maps, hostile factions and summoned units. Target checks cannot guarantee isolation of every secondary effect. Full synchronization of queued and in-flight spells, clock transfers of Smart's transient timers and parallel map simulation remain unverified.

## Right-click in LFS Gizmos clusters in 1.3.4

Open a cluster and right-click the spell tile to switch between manual and automatic casting. Left-click still casts. Ctrl+right-click keeps the LFS arrangement menu, and right-clicking empty space keeps the folder menu. Edit mode, preview buttons and unrelated gizmos keep their existing controls.

The tile uses Mana Odyssey's normal spell handler, including Shadow Keep's special action. Summons use ColonyTogether's existing SetAuto request. The additional mage network action in 1.4.0 is active only with the verified SmartAutoCast build. Test both a mage and a Sproutling from each seat and compare the mode on both clients after a tick and a reconnect.

To exercise the installed LFS Core and Gizmos assemblies offline, add `--clusters` to the default Mana probe or the `--isolation` run below. The probe sends input through the real compact buttons and simulates rendering, window occlusion, audio and network transport.

## Aetherion timers in 1.3.3

On ColonyTogether 0.63 and 0.64 the host moves Timber deadlines and optional Sproutling treatment times with each affected pawn. Reading another colony's clock does not consume the wait. World midnight only clears Timber records old enough for every map, including paused maps. A successful placement starts the shared eight-hour Timber cooldown at default settings. The patient limit remains off by default. When enabled its default wait is 1,200 local ticks.

The integration detects Spell Balance in the former Healing Sap package. It also supports the older Resources 0.2.0 and Healing Sap 0.2.1 packages independently. Disable retired Resources and Combat when upgrading to Spell Balance. Check for “Aetherion clock transfers enabled” after startup. If the optional hooks cannot bind on a different build, avoid these timers with separate clocks.

Existing Aetherion saves retain their fields. A transfer to a very young map can put the previous treatment before tick zero. OwnClocks saves the remaining offset in a separate pawn field in this case. It keeps the original timer format readable. Earlier incorrectly dated saves cannot be reconstructed.

## Legacy Colony Autocast support

Aetherion retired Colony Autocast. Remove old copies on every machine when switching to another autocast mod. The ownership guard only runs if the legacy Aetherion assembly is present. The new SmartAutoCast hooks are independent of this legacy guard. With 0.2.1, only the host can select a patient or schedule an automatic job in a multiplayer session. Ownership must be known, positive and identical. The policy runs during selection, before payment and for delayed effects. It covers every colonist in the scaled Cheer area. The original 0.2.0 release receives the same filter on individual candidates. No new network action is registered.

Automatic support uses stricter rules than deliberate allied orders. Allied Care remains available for manual casts. In single-player the ownership policy leaves the Aetherion behavior unchanged. If the startup log warns about an unavailable ownership hook, keep automatic profiles disabled until the integration is restored.

## Cluster artwork in 1.5.1

Update LFS Gizmos to 1.10.0 or later for compact spell icons. LFS now owns the sizing of mage and summon artwork. OwnClocks no longer patches SpellButton.Draw or DrawSummon. Older LFS builds can show oversized icons. On compact cards LFS can omit the name, AUTO and cost labels. Check the full-size button or the actual casting mode when comparing states.

The right-click bridge remains active because the LFS compact renderer bypasses Mana's full-size input method. SmartAutoCast's PEACE badge uses the canvas supplied by LFS. Test a ready spell, a disabled spell and a summon at two UI scales. On the host and a guest, check one AUTO change per right-click, Shift + right-click for PEACE, and Ctrl + right-click for arrangement. Reopen the cluster and reconnect.

This probe reads the installed LFS definitions, calls its drawing prefix and finalizer with the actual Mana methods and checks state restoration. It does not render a frame. Use the cluster input probe above for commands and simulated multiplayer requests.

```powershell
dotnet run --project MPCompat_ManaOdysseyOwnClocks/IconTests/IconProbe.csproj -c Release -- "$env:RW_WS/3846855664/Assemblies/AManaOdyssey.dll" "$env:RW_WS/3864299640/Versions/1.7/Assemblies/UIRethemedGizmos.dll"
```

## Allied spells in 1.3.0

On the verified Mana Odyssey 1.0.5.1 and ColonyTogether 0.63 or 0.64 builds, form an alliance and enable **Medical care and beds** in both directions. Each colony can withdraw its consent separately. Use the usual spell bar or Spellbook to target a living ally on the same map. Look for “Allied spell care enabled with mutual medical permissions” on startup.

| Purpose | Supported targeted spells |
| --- | --- |
| Wounds and illness | Mend, Mending Water, Stanch, Purge, Undo, Regrowth, Healing Sap |
| Wards and protection | Aqua Veil, Mana Armor, Aegis, Ice Mirror, Nightcloak, Never Alone, Second Chance |
| Other support | Vitalize, Blessing, Empower, Mana Transfer, Quicken, Tailwind, Muse's Gift |
| Mech support | Field Weld, Jumpstart, Iron Shell |

Mending Water heals an allied player’s pawn without creating the wet zone that increases cold vulnerability. Self casts and wartime effects retain their native behavior. Summons use the separate native command below.

The host checks the caster’s pending spell for the exact job, its target, both colonies, their alliance, war records, medical permissions and the spell’s effects. This extends the patient exception in ColonyTogether’s job check. All other order restrictions continue to apply. A truce alone gives no access. Forged spells, control, displacement, harmful effects and unreviewed spells receive no exception. The original cast protocol and save format are unchanged. Test actual health changes, costs and reconnects in a disposable game before using a campaign save.

## Fixes

- Clamp `CompManaCast` mana to the range 0–MaxMana and use non-negative elapsed ticks.
- Repair already-negative saved mana on the host or in single player during load, never by client-side mutation.
- Resolve the pawn's map-specific OwnClocks tick for mana and spell cooldowns when the complete native clock API is available.

## Summon casting in 1.2.1

Manual casts by a summoned pawn use a separate command. In 1.2.0 a guest could see the Sproutling’s Healing Sap circle and start a local cooldown without sending the order to the host. This update enables ColonyTogether’s bundled summon handler on the same verified builds. It forwards manual casts and auto-cast toggles for all Mana Odyssey summons. ColonyTogether checks control of the summon and its master, the learned summon spell, cooldown, map, range, line of sight and ally targeting. Mana Odyssey still schedules and applies the spell.

Check for “Native ColonyTogether summon orders and auto-cast enabled” on both sides. A failed summon registration removes only the summon hooks and logs a warning.

## Native spell support in 1.2.0

Mana Odyssey 1.0.5.1 stores cast context by job ID. ColonyTogether 0.63's bundled Mana Odyssey module skips the installed build during startup. Version 1.1.0 used a separate order relay, which left guests without the native visual channels.

Version 1.2.0 removes that relay. For the verified pair of assemblies, the add-on supplies the bindings skipped by the native installer. ColonyTogether handles CastSpell v3, held spells, temporary effects and persistent auras. The add-on leaves the spell button alone. It uses Harmony in memory and leaves the Workshop files and shared Council compatibility list unchanged. Other builds use their own upstream support. This change does not enable unrelated features such as Council or Spellforge management.

## Installation

Stop the game and server. Replace the complete `MPCompat_ManaOdysseyOwnClocks` folder to RimWorld\Mods on the host and every client, using matching builds. Enable after Harmony, RimWorld, ColonyTogether and these target/related modules where installed: `JellyCreative.AManaOdyssey`.

On the supported 0.63 pair, check both logs for “Native ColonyTogether spell orders and visuals enabled”. A failed installation removes this integration’s Harmony hooks and requires a restart. To roll back, restore the previous matching folder on every seat before restarting.

## Validation and limitations

Root probes check the optional clock bridge against installed CT. That bridge uses reflection because v11 does not directly expose per-colony OwnClocks ticks; it does not replace the official ManaOdysseyMultiplayer add-on for Spellforge/Council/windows. Verify mana regeneration and cooldowns across colonies running at different speeds, reconnect and load.

With RW_GAME and RW_WS set, run `dotnet run --project MPCompat_ManaOdysseyOwnClocks/tests/Probe.csproj -c Release` to exercise the installed handlers with simulated transport. The probe checks Mana Shield and Pall of Smog orders, effect delivery to a guest renderer, aura timing and held-spell state. It skips texture loading and GPU drawing. The Sproutling fixture also runs the real guest and host handlers, schedules a manual cast and invokes its release callback. It uses texture-free spell steps, measures the actual food bar on an isolated need and stops at the healing effect. At rank 3 and 2× potency, Spell Balance 0.3.0 or Healing Sap 0.2.1 raises a 5% food bar to 33% with default settings. Run again with `-- --refuse-visuals` or `-- --refuse-summons` to check each registration failure separately.

For a live check, disable auto-cast on a Sproutling, select an injured, hungry ally within sight and order Healing Sap as a guest. After the circle and sap drop, confirm food and injury changes on the server and guest, one cooldown and no second cast. Re-enable auto-cast and verify the host setting. Compare with a normal mage cast and repeat after reconnecting.

### Optional Aetherion probe

The default probe still runs without Aetherion. For a combined run, set `RW_GAME` and `RW_WS` as above and set `AETHERION_MODS` to the directory containing the standalone mod folders. Run these commands from the MPCompat repository root.

```powershell
$probe = 'MPCompat_ManaOdysseyOwnClocks/tests/Probe.csproj'
dotnet run --project $probe -c Release -- --aetherion
dotnet run --project $probe -c Release -- --isolation
```

The current default loads Core Mastery and Spell Balance, installs the OwnClocks hooks and exercises the guest and host handlers with simulated transport. Set `AETHERION_SELECT` to `Rebalance` or `Nutrition` to test either module alone. To check an older build, supply its DLLs and include `ColonyAutocast` in the comma-separated selection. The original five-module layout also includes `Combat` and `Resources`. Each run needs a fresh process. To test failed registration, add `--refuse-visuals` or `--refuse-summons` to the first command separately.

When the legacy Colony Autocast module is selected, the probe also covers shared-faction ownership, unknown owners, reassignment, guest rejection and single-player. The second command includes the same checks and exits with code 1 if any isolation assertion fails. It uses a real CT map clock and invokes `ColonyClockModTables.Shift` on a synthetic set of transferred objects. It exercises both transfer directions, paused-map cleanup, pending reservations, treatment at the exact boundary and a timer save and reload after a transfer near tick zero. It stops short of an actual caravan move. A Mend candidate can pass evaluation without a job reaching the host. A guest HUD check supplies the same state to both roles and does not prove replication.

For live validation, start each seat with matching builds, load order and settings. Restart every process after changing Aetherion settings. Test distinct factions and a shared-faction visit, revoke Care mid-order, compare paused and faster colonies across world midnight, move a mage and patient in both directions, save, reload and reconnect. Verify that one paid order produces one effect and one cooldown. If using a separate autocast mod, test host authority and colony ownership separately.

The shared offline harness runs with `dotnet run --project tests -c Release` (from the repository root; see [root README](../README.md)).

See the [three-colony live test checklist](../THREE-COLONIES-TESTS.md). Offline tests do not establish multiplayer runtime compatibility.
