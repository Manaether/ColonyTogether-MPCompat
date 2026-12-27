# Spellbook 1.7 multiplayer audit

Installed target: MRK.spellbook, Workshop 3727983758, 1.7/Assemblies/MRK.Spellbook.dll. ColonyTogether: 3825809806, API v11.

## Findings from installed assemblies

- MagicBookGizmo.ProcessInput opens/toggles MagicBookWindow. The popup retains a MagicBookMultiContext; selecting a different book rewrites that context.
- MagicBookWindow.DrawGizmoTile invokes the wrapped entry.Gizmo.GizmoOnGUI directly. HandleGizmoResult interprets Interacted/OpenedFloatMenu and ProcessEntryInput invokes gizmo.ProcessInput + ProcessGroupInput. Ability commands also group ability commands. Right-click may instead open a FloatMenu containing callbacks.
- MagicBookEntry has a stable-at-draw Owner reference plus Signature; MagicBookOwnerCapture obtains associations by enumerating selected objects' gizmos. A nested tile can belong to a different object than the selection's first item, or be ambiguous.
- ColonyTogether NativeGizmoRelay serializes selected Thing IDs, command identity and choice keys. CompatPlayers.GizmoSelection invokes registered subject providers and substitutes a single spawned Thing ID when one exists. Thus a scoped provider can preserve the clicked entry's actual owner without bypassing authority.
- NativeGizmoRelay explicitly bypasses transport when GenericLocalWindows.Running. Registering MagicBookWindow as a blanket local window before child action routing has been verified could allow gameplay commands to execute only on the client; this module deliberately does not do that.
- MagicBookGameComponent persists a save-scoped gameId and migration flag; MagicBookSettings persists included/excluded signatures, entryRules, collapsedGroups, groupOrder, entryOrder and other UI preferences. This patch does not change settings persistence or editor semantics.

## Experimental patch

Register a subject provider and scope it only around drawing/handling/processing an individual Spellbook entry, restoring the preceding scope in a Harmony finalizer. Use the actual spawned Thing owner when unambiguous. For null/non-Thing/unspawned owners, retain the native selection. No custom RPC, no change to global selection, no arbitrary delegate execution, no blanket local windows, and no removal of ownership checks. Native transport still resolves and validates the command; if it cannot resolve the hidden entry, further targeted routing may be needed. Right-click FloatMenu callbacks can run later outside this scope; do not claim those fixed.

## Live test matrix (disposable save, matching module on host/client)

1. Host and guest open/close Spellbook and switch individual books. Confirm popup scope does not follow another user's selection; right-click rename/edit/toggle storage.
2. Select two pawns or buildings with similar gizmos. Click a nested action belonging to owner B; verify B alone changes through host, and no other owner changes.
3. Test nested draft toggle, allowed job action, building toggle, ability target (cancel and confirm), then grouped ability behavior. Confirm effects and replicated state, not just animation.
4. Test child right-click menu options, context switches, drag/reorder, Locked/Toggle release modes and targeter reopen. Mark any still-failing callback explicitly; compare native gizmo versus wrapped one.
5. Attempt a prohibited command on a foreign colony's pawn/building. Expect host refusal/no state change. Verify reconnect and owner switching.
6. If needed, log only action type + owner Thing ID before native relay and verify actual host target. Do not mark the entire popup local before the child commands have an explicit authoritative route.

No multiplayer runtime test has been performed; package is experimental, not ready for unquestioned production use.

## Shared per-character layout (1.1.0, staged)

- Native Spellbook separates groups by optional `GroupScopeFor` but stores the list in client-local `ModSettings`; include/exclude uses a global signature. The compatibility translates pawn entries only into a stable `save:ctspellbook:thing:<thingIDNumber>` scope plus a reversible scoped signature. This is purely for the Spellbook layout (the original Gizmo and Owner are retained). Its per-pawn automatic membership baseline is the game's default abilities-only, so controller A's global auto-store settings don't reorder controller B's book.
- `PawnBookStore` stores group names, ordering, collapse/expanded state, sort, assignment, entry order and include/exclude in the server save by actual pawn ID. Host resolves the Pawn RPC argument and validates `Multiplayer.CanControl(Multiplayer.CurrentPlayer,pawn)` for read and write. No caller-supplied player ID. Only living spawned controlled pawns are editable; mapless or inaccessible pawns are not fetched. Non-pawn books, physical window position/size, release mode and generic mod options are untouched.
- Copies of shared layout are local caches; they are removed from native ModSettings serialization and reattached after write. Group mutations coalesce per UI frame, cross-pawn group edits are rejected, and an optimistic revision ensures concurrent edits do not silently overwrite an earlier controller. Poll visible books every 1.5s, fetch on selection and after reconnect; failed or conflicting writes restore authoritative data. A first host read may import exact native save-ID/ThingID groups only (not ambiguous global signatures or old unscoped owner keys). New layout otherwise uses default abilities only.
- The 1.7 target assemblies and real ColonyTogether codec were used in isolated probes: same spell signature in two distinct pawn groups, native rename and ordering, visibility, stale write refusal, second controller updating same pawn, separate pawn independence, local settings file excludes shared data, actual Verse fixture save/reload. Compile clean. No live multiplayer runtime test yet.

Additional test cases: two users controlling the same pawn, open books on both clients; create group, toggle entry storage, rename, drag group and entries, move entry between groups and compare after 1.5s. Test two distinct pawns with same ability signature; edits must not affect second pawn. Save server, reconnect, restart from save; verify exact ordering and visibility. Simultaneous edits should preserve first accepted revision; rejected client reverts and can retry. Select foreign pawn and verify server refuses writes/read; keep non-pawn and SP behaviour intact. Check CT startup registration and action declarations before testing. The nested click bridge remains experimental.
