# Search and Destroy feedback / RimWorld 1.7 / ColonyTogether 0.63

## Native code review and reproduction
- Workshop 3232242247, SearchAndDestroy.dll. Both Melee and Ranged native toggle factories capture a concrete ExtendedPawnData from Base.Instance.ExtendedDataStorage.GetExtendedDataFor(pawn). Their isActive closure reads that object's SD_enabled. Their native action flips it and calls pawn.jobs.EndCurrentJob.
- ExtendedDataStorage is a WorldComponent with a deep-Scribed Dictionary<int,ExtendedPawnData>. Network or load application can replace dictionary values; an already-created gizmo retains the previous record until refreshed. Isolated test of the actual native getter reproduces this stale state after replacing a record; the same cached getter returns the new state after this patch. This establishes that mechanism, not the exact observed networking timing.
- CT's NativeGizmoRelay sends native commands through the host and calls OrderEcho.Toggled. OrderEcho keys generic echo by ChoiceKeys.Of(toggle) plus selected object IDs and discards it on rejection, replica sequence or a five-second timeout; OrderEchoToggleBox temporarily changes rendering. This does not necessarily mean the deep-Scribed component has already refreshed or a cached native getter has the new record.
- Public API v11 SendNow accepts GameComponent, WorldComponent and MapComponent; the installed CompatApi calls host.ComponentChanged(component). Native toggle is unchanged; prompt publication is allowed through this existing API.

## Fix
- Patch exact verified native closure getters (both types) only in MP, with read-only lookup of SD_enabled in current WorldComponent by pawn ID rather than captured object. Absent record is false and no insertion. Solo unchanged.
- For existing native host action only, refresh its captured pawnData from current native storage immediately before the untouched method runs. Same toggle and job interruption, no new custom RPC; requests and authority remain CT's original native command path.
- Coalesce changes made in one group/frame and publish the exact native WorldComponent with public SendNow on the next host update. Failed or unavailable publication falls back to normal replication, no retries or client writes.
- Optional bounded per-pawn echo supplements OrderEcho.Shown only for demonstrably single selection and controllable exact native Search and Destroy command. It observes IDs from native OrderEcho.Toggled and native Answered callbacks (no new transport), retaining expected display through state replacement/recreation until ack plus real value, rejection or five seconds. Different pawns, selection, game/player change and late replies isolated. Multiple selection retains native echo/grouping and normal authoritative action semantics. Optional hook failure leaves core intact.
- This module is independent from MPCompat_RunAndGunFeedback and does not alter other toggles.

## Tests
Build:
    dotnet build .\MPCompat_SearchAndDestroyFeedback\Source\MPCompat_SearchAndDestroyFeedback.csproj -c Release
Probe:
    $env:RW_WS='C:\Program Files (x86)\Steam\steamapps\workshop\content\294100'
    dotnet run --project .\MPCompat_SearchAndDestroyFeedback\tests\Probe.csproj -c Release

28 checks on actual installed native closure + component types and simulated transport. Covers both native getter shapes, retained stale closure reproduction and corrected lookup, missing data read-only, real native host toggle and job end once, coalesced host publication, client nonpublication, previous request ignored, echo timeout and rollback, authorization/selection scope, Harmony bindings on installed CT methods.

## Live test required
- Host/client with same mod list, start with single drafted ranged pawn and then melee. Click Search and Destroy from native gizmos. Verify immediate visual feedback, server-authoritative state in both views and no delayed reversion. Observe exact button label, time and client mode if still delayed.
- Repeat with Spellbook retaining the same selected pawn, swap away/back, rapid twice, and multi-selection. Confirm jobs and pawn states result only from native host commands. Other pawns' buttons unaffected. Optional pawn-specific echo only covers single selection; grouping remains native.
- Disconnect/reconnect and confirm no pending read or stale visual; actual native saved SD_enabled remains authoritative.
- Pause the game and test host update publication. If CT normal replication remains slow despite SendNow, capture the actual live state and client mode to distinguish networking delay from UI delay.
