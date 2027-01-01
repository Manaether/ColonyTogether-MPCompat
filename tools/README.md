# Recording a compatibility check

## Run multiplayer regressions

First read [the context checklist](../MULTIPLAYER-CONTEXTS.md) and identify the visible outcome for each affected player. From the repository root, set `RW_GAME` to the RimWorld installation and `RW_WS` to the Workshop content directory for app 294100. Use PowerShell 7.2 or newer and the .NET 10 SDK.

```powershell
./tools/Run-Regression.ps1 -Module Shared,LfsResearch
./tools/Run-Regression.ps1
./tools/Compatibility.ps1 -Check
```

The first command selects focused projects by folder suffix. Shared runs the common checks. The second runs the shared test project, all discovered module test projects and selected extra modes. It collects failures and prints a temporary log directory. Review skips, especially features that require a live Unity loader. The runner copies the current workspace to a disposable directory. Some projects exercise packaged DLLs while others rebuild from source there. Build and verify changed release DLLs separately. Pawn Motion's unfamiliar-build check uses a scratch copy of the framework. The runner never starts RimWorld or the server.

The third command checks local package evidence and the module review table. It cannot certify multiplayer behavior. Repeat the relevant live cases on a backup before marking them confirmed. The detailed guides list extra combinations outside the baseline runner.

## Record the build

Each module’s `compat.json` describes the latest recorded build in `testedAgainst`. `compatibilityHistory` keeps up to 24 older records, newest first. The ordinary `status` describes the scope of the fix. Test evidence is specific to one combination of files.

Copy the name from the primary Workshop mod’s `About/About.xml` into the `mod` field of `compat.json`. Use the same name with the `[AE-MPCompat] - ` prefix in the compatibility mod’s `About/About.xml` and README heading. When multiple fixes target the same mod, give each a distinct `feature` field in `compat.json` and append ` - Feature` to both titles. For example, `"feature": "Pawn Motion"` produces `[AE-MPCompat] - RimWorld Multiplayer - Pawn Motion`. Keep `mod` unchanged. Describe the fix and any additional targets in `covers`. The offline check verifies the About title and rejects duplicate titles. Recording a build also checks the primary Workshop name.

For a standalone fix targeting RimWorld itself, use `"targetKind": "core"`, omit the Workshop ID and supply one `Ludeon.RimWorld` target with file paths relative to `Data/Core`. Give the module its own title. The ColonyTogether record documents the multiplayer test environment. Keep runtime dependencies in About.xml.

List editable settings in `testedAgainst.configFiles`. This script verifies the shipped files. RimWebSort reserves `patchFiles` for its supported assembly, Def and Patch paths.

## Review a change

1. Open **Multiplayer → Compat Fixes** in RimWebSort, select **Needs review** and download the **Revalidation report**. Compare the installed and tested versions and hashes. An updated DLL can keep the same version label.
2. Check the target paths in the manifest against the files actually loaded by RimWorld. Include every target required by the test. The XML-only Robotics fix has no multiplayer dependency. Optional extensions outside the list remain unverified.
3. Build the release and run the [relevant offline checks](../README.md#run-the-checks). Use the exact files intended for distribution. If the patch changed, update its version in `About/About.xml` first. Use the [live checklist](../THREE-COLONIES-TESTS.md) for a separate multiplayer result.
4. Use PowerShell 7.2 or newer from the repository root. Set `RW_GAME` to the game directory and `RW_WS` to the Workshop content directory for app 294100. For example, after a passing research probe with no multiplayer retest, run the following.

```powershell
./tools/Compatibility.ps1 -Record MPCompat_LfsResearch -Offline passed -Live pending -Note 'Guest-first queue probe passed. Live reconnect pending.'
./tools/Compatibility.ps1 -Check
```

The command reads the patch version and file hashes, game version, Workshop About versions, managed module IDs and file hashes. It saves the previous record when the evidence changes. Review the diff before publishing. Report a confirmed regression with `failed` only when the exact combination failed. Missing dependencies or an incomplete check belong under `pending`. Live success uses `confirmed`. Never include personal paths or player data in the note.

## Maintain the matrix

Run `./tools/Compatibility.ps1` to regenerate the README table from the manifests without reading installed Workshop files. Add `-Check` for a read-only check of the table, record structure and shipped patch files. A rebuilt DLL can differ from the shipped file. Record changes only after checking that release.

When adding a module, use a neighboring manifest as the template. List the package ID, Workshop ID and relative files for each component. The tool reads the paths already declared in the manifest. For a reviewed host API upgrade, include `-HostApi 12` with `-Record`. This updates the ColonyTogether API file and version together, including a duplicate framework target such as PawnMotion. The bundled v11 facade stays in patchFiles. Review other file paths manually when upstream layout changes. Preserve the old paths in history when changing the template. Avoid bulk reconfirmation after Workshop updates.

RimWebSort compares SHA-256 file contents, including the ColonyTogether prototype and API DLL where applicable. Managed module IDs provide another reference for code review. A passing offline check can cover only one part of a mod. The matrix makes no claim that every feature, optional dependency or saved campaign has been tested.
