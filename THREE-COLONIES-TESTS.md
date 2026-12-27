# Three Colonies — compatibility test checklist

Do this on a disposable multiplayer save, with matching builds for the host and every client.

1. Startup: the Progression Robotics fallback defines the missing FernySpacerStart tag only if no definition exists. This grants no research. Trade UI Revised is temporarily disabled to isolate the MIM trade-currency error; test one ordinary trade and one MIM custom-currency trader. Re-enable Trade UI only after a controlled A/B test.
2. Seed bundles: owner group A opens one crop, B must not unlock it. Open identical bundle in B, confirm both independent. Cohabitants in group A and A's other colony maps should share unlocks. Test mixed-owner grower selection, duplicate bundle, greenhouse/hydroponics, recipe and transfers. Reconnect/load save and verify. Existing legacy global unlocks are not assigned retroactively because owner is unknowable.
3. Architect quick access: A changes favorites order, B does not change; both players share the same faction and test same colony. Reconnect A and B after host saves. Each retains own list.
4. Schedule: A adds a 24h template, B adds a different template with the same displayed name. Save and reconnect both. Apply A's using a controlled pawn and verify the host and other client observe only actual timetable changes. Attempt a pawn A cannot control; no mutation.
5. Work: same test for personalized templates and per-player role labels; applying a template uses the existing MPCompat work priority relay. Editing a personal template does not auto-reapply to shared pawns in MP; use explicit Apply or Reapply. Legacy shared role labels are not migrated because their origin cannot be attributed. Verify explicit reapply, undo, removal and reconnection.
6. Portrait order: on one shared colony A and B reorder the same two pawns in opposite directions, verify no change to the other view. Save/reconnect, ensure both layouts return. New pawns use native initial order unless changed; no global displayOrder writes from the compat.
7. Spellbook: inspect opening/closing, child command click, right click, targeting cursor, grouping and multi-selection, plus reconnect. The experimental shared pawn layout module persists groups, order, inclusion and visibility in the host save; two controlling players must see the same layout, while distinct pawns remain independent. Check edits, concurrent revisions, rename and save/reconnect. See `MPCompat_Spellbook/AUDIT.md`. Full compatibility remains unverified.

8. My colony quest filter: starts enabled after a fresh multiplayer load, filters owned/shared quests, permits manual opt-out, preserves that choice while reopening the tab.
9. RunAndGun: verify client visual acknowledgment, host accepted/rejected requests, timeout, fast repeated clicks, two selected pawns. Search and Destroy: cached getter now resolves the current per-pawn record; compare immediate visual echo, host-confirmed state, multiple selection, native gizmo vs Spellbook and reconnect. Verify rejection rolls back. Run and Hide has no separate toggle.
10. Bullet Sounds: compare host and guest audio near/far, camera changes, same/different map, missing context, native sounds and duplicate suppression. Do not equate offline codec checks with actual audio playback.
11. Better Trees: check visual rendering and map switching; validate multiplayer gameplay unchanged.

12. Visual Progression Meals, Hemogen Vials and Chemfuel: produce equivalent items in two colonies at different tech levels; verify per-colony appearance, stack compatibility, carrying, trade and reconnect. The shared framework deliberately prevents differently styled items from stacking.
13. Simple Warrants and Progression: Warrants: test quest/offers and map sites, assign and complete a warrant, verify colony ownership and quest-stage persistence.

Offline verification: project build, PlayerPreferences Probe (includes actual Verse Scribe fixture), Agriculture Probe, full regression suite passed. These checks do not replace the live host + guest + shared-colony tests. Keep the config backups until testing is complete. Server-side partitions separate behavior, not a confidentiality guarantee for anyone who has the raw full save.

## First audit wave - experimental builds

Use a fresh disposable world and identical DLLs on the server and each client. ColonyTogether 0.63 documents same-PC joining; two isolated save/config directories may be useful for the preflight, only if they really create distinct player identities and owner groups. This does not replace a real multi-machine check. Test one changed cluster at a time; stop on cross-colony state leakage, a refused action that still mutates state, double costs, or save/reload discrepancies.

1. **Technology / visual progression:** Start tribal and industrial colonies with separate research. Confirm actual research costs differ, guest completes a research threshold, host and guest agree on levels, and neither other colony advances. Compare Gravship quest gating and pending Robotics quest target after reload (including no researcher or unavailable home map). Compare new meals, hemogen and chemfuel, blueprint previews and screen catalog. Old stock must keep its historical style; transfer, split and consume across different ages. Repeat under CT map worker multithreading.
2. **LFS Saves:** Guest cannot invoke LFS single-player quicksave/load or alter the host save folder/rotation. Host/server native save, autosave, exit transfer, admin rights, rejoin work; leave MP and verify original solo LFS behavior.
3. **MIM requisitions:** Two owners request the same item independently while two maps of the same ownership group share a cooldown. Verify costs/deliveries only once, host/guest cooldown UI, divergent map clock speeds, save/reconnect and one-time migration of legacy cooldowns.
4. **RimCities:** Two colonies generate quest candidates on the same tick without mixing home maps; verify CT native city entry, visit, quest lifecycle, expiration, reward, abandonment, and reconnect. Do not equate this patch with full quest/travel support. Test Almost There / Simple Warrants native coverage; test the optional Walk the World edge relay separately.
5. **DMS and Synthriada:** Verify extradition allowed for intended quest owner only and refused for outsider/spectator. With Gene Farm experimental add-on, test guest-host operation and abort, own vs foreign pawn/resources, failure/no double spending, progress/comp replication and reconnect. Occultech sanction and Deviant global hunt/fleet state are still unresolved; require a Fortified/DMS joint design.
6. **Deferred UI:** Test Mine Sight (shift vein mark vs single cell), Nice Bill Tab (insert/reorder) and Simple Sidearms (equipment/do not permit foreign action) against native CT before adding additional bridges.

## Follow-up audit of the 198-mod profile

The offline probes use the development assemblies. The active 198-entry configuration still describes the pre-deployment installation. A successful build does not put those binaries in the game. Keep the existing saves and Workshop files untouched. Only prepare matching local copies with RimWorld and the CT server stopped. Start with a new test world and two independent identities. Record the build and owner IDs in test notes, not in this repository.

### First-wave acceptance checks

| Area | Offline evidence | Required network check |
| --- | --- | --- |
| #122 / #123 Tech Advancing | Shared definition, separate CT banks, real TA cost modifier and a temporary missing pick. A tribal start now retains its recorded origin. | Use The Elysian Descent (PlayerTribe) with The Iron Covenant or The Crimson Covenant (PlayerColony). Record the same project's costs, cross a threshold only in the guest group and compare after reconnect. Verify the initial ticks before replication separately. |
| #28 LFS Saves | Injected failures after changes 7, 23 and 26 restore Harmony ordering and allow a retry. | Confirm no LFS client file writes. Check native host autosave and manual save, then solo hotkeys after leaving. |
| #171 Synthriada | The RPC remains inactive until all hooks and CT registrations succeed. | Link a foreign bank and a foreign pod. Compare displayed genes, operation cost and success chance before and after linking. A co-owner can start and abort. A foreign player or spectator cannot. Check the host charges exactly once. |
| #158 WH40k | Host converts the remaining duration once. Unknown rules and missing clocks defer conversion. An unavailable scoped hook blocks separate-group requests. | Use different home speeds and a paused save before the first tick. Rejoin, advance past expiry and save again. Verify both same-group maps share a deadline and the second group can order independently. Multiple possible clocks can overestimate a legacy wait. |

### Next travel and ownership tests

Run `dotnet run --project tests/Probe.csproj -c Release -- --three-colonies` with the profile dependencies installed. The optional diagnostic reports upstream risks even when its assertions pass. It never creates a map or opens an actual dialog.

### #88 Edge arrival with no travel

A player reported no response on reaching the edge. The affected seat was a guest connected to a dedicated server running on the same PC. The draft state at the time is unknown. The installed 1.6 detector checks local selection on the simulation tick, at intervals of at least 64 game ticks while viewing the map. A drafted pawn needs the outermost row or column and a position different from the last recorded entry. The detector stores the attempted position before rejecting water destinations. The optional probe exercises the real predicate with a dummy pawn on all four edges. Clearing the host selection makes the same pawn invisible to the detector. CT's native tick gate rejects the client role and allows a ready host. These observations explain a possible missed guest trigger. They do not establish which condition failed in the reported session.

On a disposable world, use a walkable land neighbour. Keep one drafted pawn selected on the map for at least 128 unpaused game ticks. Compare the host and guest separately, then repeat with host selection cleared and with an adjacent edge cell. Log detection, destination choice, map creation and transfer separately. A disabled preview skips the confirmation dialog, so check the actual map change. Do not solve this by running generation on the client.

### Guest casting

Use matching builds on a disposable dedicated server and guests. With one controlled pawn, cast from the normal bar and again from Spellbook after cooldown. Repeat on an allied map. Compare the caster, target, job, mana, effects and cooldown on both seats.

- Verify “Native ColonyTogether spell orders and visuals enabled” in each log. Check Mana Shield on the caster and an observer. The circle and attached aura should each appear once, and the aura should disappear on expiry. Start a held spell, steer it and stop it. Verify the effect ends for both players.
- Mana Shield should consume mana once. Aim Pall of Smog at a valid cell, cancel once and then cast. Check that the selected variant reaches the same cell. Test an out-of-range target, depleted mana, changed artefact and revoked control.
- Use Ethereal, then Corporeal when available. Verify the form changes once, cooldowns apply and an unrelated ability keeps its original behavior. Check for a clear refusal if control changes.
- Reconnect and verify the host and guest agree. Check that solo behavior is unchanged.

### Experimental edge relay

Test [MPCompat_WalkTheWorld](MPCompat_WalkTheWorld/README.md) separately, with the dedicated host showing no selection. Start with one guest-controlled drafted colonist. First cancel, move inland, then step back onto the outer row and confirm a free land destination. Repeat with two colonists. Compare the host, guest and observer pawn IDs before and after transfer. Verify that only the requester changes view, exactly one camp exists, the correct faction controls it, and all pawns arrive once. Return to the group's existing home and check empty-camp cleanup, save, reload and rejoin. Confirm foreign and mixed selections, spectators, revoked control, occupied tiles and invalid requests do not move anyone. A late refusal can leave a generated map. Stop if copies disagree. Repeat in solo with the original preview setting.

#### Allied visits with v3 actions

Use matching builds and two allied colonies. Enter the other player's loaded home first by caravan, then on foot. Each time move inland and walk back out with only your own drafted colonists. Check faction, inventories, pawn IDs and control after a return home and after a departure to free land. Repeat with different map clocks and check for a delayed caravan before retrying. Reject mixed parties, an unregistered home, a changed target, revoked alliance before entry and hostilities. After a peaceful alliance ends, verify that visitors can still walk out.

#### NPC settlements with v3 actions

Use an unoccupied surface settlement next to a home or exploration map. Compare the host, requesting guest and observer. Log the settlement ID, faction, group, caravan, pawn IDs and inventory before departure and after reconnect.

1. **Trade.** Send a guest with a negotiator. Only that guest should focus the stationary caravan. Use the normal Trade command, cancel once, then buy and sell. Verify stock, money and items change exactly once. Check rejected trade with a hostile faction, disabled Social and missing trade permission.
2. **Raid.** Cancel the second confirmation at a friendly settlement. Verify no movement or diplomatic change. Repeat with explicit confirmation on a disposable save and separately attack a hostile faction. Check one map, defenders, goodwill, drafted entry, letters, clock and control. Verify no other colony gains pawn control.
3. **Return.** Retreat from an active encounter, then separately defeat the settlement and test the ruined map. Check an edge return with inventory only. On another run, use Reform caravan with selected loot and confirm it arrives once. Check empty map removal, host save, reload and rejoin.
4. **Races.** Test an occupied settlement, another player's base, attack cooldown, changed relations, a replaced target and revoked control. Try a double click, disconnect and slow map generation. Never retry a timeout until host and guest agree on the party location. Stop if a party splits or stock duplicates.

### Other observed paths

1. **#88 Walk the World.** The installed 1.6 fallback queues two callbacks in `ShowChoosingWindow` and returns the initial empty list before either callback assigns a new one. Static inspection also shows `GetLeavingPawns` handles Selected and AlwaysAsk only. Everyone falls through. The old Unity settings type cannot be loaded by this standalone 1.7 probe. Map generation precedes final passenger selection. The selected route reads the current screen and selection again, and the world caravan button has a separate route. Avoid these upstream travel commands in the campaign pending a disposable-world test. Check a changed selection after confirmation, two groups on one map, a disconnected requester, cancellation and repeated clicks. The experimental edge relay binds the origin map, tile, exact pawn IDs and requester before generation. The host must recheck control, presence, edge eligibility and destination for every passenger, reject empty or stale requests, and create at most one caravan. Keep camera and selection changes on the requesting client.
2. **#125 Almost There and #190 Simple Warrants.** The installed rest command cycles 0, 1, 2, 0 on one component without changing the other. The CT warrant handler rejects empty and oversized IDs. No network delivery or valid payout is demonstrated. Check two caravans with different rest policies and compare ETA and fatigue on reconnect. Accept a warrant as guest, repeat the click, verify payment, recipient map and cancellation.
3. **#154 / #164 DMS and Fortified.** The probe inserts two synthetic hunts for the same definition with distinct bound pawns. Reversing the list reverses the result of `InstanceOf(def)`. DMS fleet suspension and resume enumerate all tracked hunts. A joint design needs a durable owner group plus hunt identity for lookup, bound pawn, active instances, map timers, sanction projects, pending grants and fleet effects. Resolve the owner from the native quest, pawn or site before the host mutates anything. Keep unresolved legacy data separate until ownership can be established. Test simultaneous same-definition hunts, suspend one, save, reload, resume it and finish the other. Check relations and collateral factions as well as timers. No live evidence of simultaneous duplicate hunts yet.
4. **#32 Mine Sight.** Compare Shift-add and second-click removal with the marker, drag and ordinary single-cell controls. CT can replay modifiers, but its host can filter an already-marked cell before Mine Sight opens its gesture scope. Test default Shift and a custom key separately, including a vein crossing an ownership boundary. Compare every cell on host, guest and observer after reconnect. Avoid duplicating native per-cell commands.
5. **#110 Nice Bill Tab and #35 Simple Sidearms.** Compare direct bill insert/reorder with AddBill and ingredient-driven task creation. Check order, filter and count on reload. For Sidearms test equip, forced weapon, intentional drop and forget in both drafted states. Attempt each on a foreign pawn or bench. Native generic UI and equipment paths exist. Add a relay only after observing a missed command or unauthorized change.
