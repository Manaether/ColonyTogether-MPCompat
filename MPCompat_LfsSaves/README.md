# [AE-MPCompat] - [LFS] UI Rethemed - Saves

**Target:** [UI Rethemed - Saves](https://steamcommunity.com/sharedfiles/filedetails/?id=3853842975).  
**Package:** `mpcompat.lfs.saves`  
**Platform:** RimWorld 1.7, Harmony 3, ColonyTogether (`Rimworld.Multiplayer`), API v11.  
**Scope:** experimental, safety of save paths and client actions.

## Fixes

- In a multiplayer session, event-driven saves can no longer rotate or delete saves on letter receipt. Quicksave, quickload and LFS save-and-quit do not use the single-player save loader; players use ColonyTogether's native save/exit UI.
- Preserve CT's native filename, autosave behavior, autosave-slot naming, and all-save enumeration when an LFS folder is selected. Replace the six exact LFS-injected native prefixes with guarded delegates in their original Harmony slots. The wrappers keep the original owner, priority and ordering. The installer leaves other patches in place and rolls back all applied prefix changes if any installation step fails.
- Restore native save dialog rendering during sessions; block LFS folder move/rename/delete/copy and backup restore, which otherwise write files directly. Suppress LFS save-preview, sidecar and picture maintenance on the multiplayer replica. Leaving a session restores the single-player options automatically.
- Neither host nor guest receives a custom save RPC: the existing CT save rights and its server save path remain authoritative.

## Installation

Install the matching module on host and all clients after Harmony, ColonyTogether and UI Rethemed - Saves. If [MPCompat LFS Main Bar](../MPCompat_LfsMainBar/README.md) is active, load Saves after it. The save guards use Harmony internals, so recheck the startup log and probe after a Harmony update. Keep this folder separate from the original LFS mod. Remove this compatibility module to return to the original behavior.

## Validation / limitations

See [AUDIT.md](AUDIT.md) for precise contracts and deferred UI candidates. The offline probe checks the installed LFS and CT contracts, injects failures after guard installation and native prefix replacement, verifies exact prefix restoration and retry, and exercises multiplayer rejection and single-player passthrough. No campaign save is touched. A real dedicated/listen host plus guest is required to exercise CT's native save, autosave, admin rights, exit/save transfer and rejoin, and test that LFS still behaves normally afterwards. This deliberately does not add multiplayer quicksave slots, event saves, backup rotation or save preview integration.

`dotnet build MPCompat_LfsSaves/Source/MPCompat_LfsSaves.csproj -c Release`

`dotnet run --project MPCompat_LfsSaves/tests/Probe.csproj -c Release` (set RW_WS to the local Workshop content/294100 path).
