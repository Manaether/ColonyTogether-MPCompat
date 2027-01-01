#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Record,
    [ValidateRange(1,999)][int]$HostApi,
    [ValidateSet('pending','passed','failed')][string]$Offline = 'pending',
    [ValidateSet('pending','confirmed','failed')][string]$Live = 'pending',
    [string]$Note,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$utf8 = [Text.UTF8Encoding]::new($false)
$modules = @(Get-ChildItem -LiteralPath $root -Directory -Filter 'MPCompat_*' | Sort-Object Name)
# Require a problem, ownership decision and regression for every shipped module.
$review = [IO.File]::ReadAllText((Join-Path $root 'MULTIPLAYER-CONTEXTS.md'))
$row = '(?m)^\| *\[(\w+)\]\(MPCompat_\1/README\.md\) *\|(?: *\S[^|\r\n]*\|){3} *\r?$'
$reviewed = @([regex]::Matches($review,$row) | ForEach-Object { 'MPCompat_' + $_.Groups[1].Value })
$diff = @(Compare-Object -CaseSensitive -ReferenceObject $modules.Name -DifferenceObject $reviewed)
if ($diff.Count) {
    throw "Multiplayer review in MULTIPLAYER-CONTEXTS.md has missing, duplicated or unknown modules. Check $($diff.InputObject -join ', ')."
}
if ($HostApi -and !$Record) { throw 'Use -HostApi with -Record.' }
if ($Record -and ($Check -or $Record -cnotin $modules.Name -or !$Note -or $Note.Length -gt 360)) {
    throw 'Select one exact module with -Record and give a short -Note. Use -Check separately.'
}

function Read-BuildFile([string]$base, [string]$relative, [switch]$Patch) {
    $parts = $relative.Split('/')
    if ($relative -notmatch '^[\w .()+/-]+\.(dll|xml)$' -or ($parts | Where-Object { !$_.Trim() -or $_.StartsWith('.') })) {
        throw 'Invalid build file path.'
    }
    $path = $base
    foreach ($part in $parts) {
        $path = Join-Path $path $part
        if ((Get-Item -LiteralPath $path).LinkType) { throw 'Linked build file.' }
    }
    $file = [ordered]@{path=$relative; sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
    if ($Patch -and $relative.EndsWith('.xml')) {
        # Git serves the tracked LF text even when the working tree uses CRLF.
        $bytes = $utf8.GetBytes([IO.File]::ReadAllText($path).ReplaceLineEndings("`n"))
        $file.sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
    }
    if ($relative.EndsWith('.dll')) {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($path))
        try {
            if ($pe.HasMetadata) {
                $meta = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
                $file.assemblyMvid = $meta.GetGuid($meta.GetModuleDefinition().Mvid).ToString()
            }
        } finally { $pe.Dispose() }
    }
    return $file
}

function Read-WorkshopBuild($spec, [string]$ExpectedName) {
    if ($spec.workshop -notmatch '^\d+$') { throw 'Missing Workshop ID.' }
    $base = Join-Path $env:RW_WS $spec.workshop
    $about = ([xml][IO.File]::ReadAllText("$base/About/About.xml")).ModMetaData
    if ($about.packageId -ne $spec.packageId) { throw "Unexpected package for $($spec.workshop)" }
    if ($ExpectedName -and $about.name -cne $ExpectedName) {
        throw "Expected primary mod name '$($about.name)' for Workshop item $($spec.workshop)"
    }
    $build = [ordered]@{packageId=$about.packageId; workshop=$spec.workshop}
    if ($about.modVersion) { $build.version = $about.SelectSingleNode('modVersion').InnerText.Trim() }
    $build.files = @($spec.files | ForEach-Object {
        $relative = $_.path
        if ($HostApi -and $spec.packageId -eq 'Rimworld.Multiplayer' -and
            $relative -match '^Compat/Api/Assemblies/RimworldMultiplayer\.Api\.v[0-9]+\.dll$') {
            $relative = "Compat/Api/Assemblies/RimworldMultiplayer.Api.v$HostApi.dll"
        }
        Read-BuildFile $base $relative
    })
    return $build
}

function Read-CoreBuild($spec) {
    if ($spec.packageId -ne "Ludeon.RimWorld" -or $spec.workshop) { throw "Invalid RimWorld Core target." }
    $base = Join-Path $env:RW_GAME "Data/Core"
    $about = ([xml][IO.File]::ReadAllText("$base/About/About.xml")).ModMetaData
    if ($about.packageId -ne $spec.packageId) { throw "Core package mismatch." }
    return [ordered]@{
        packageId = $about.packageId
        files = @($spec.files | ForEach-Object { Read-BuildFile $base $_.path })
    }
}

function Format-Component($build) {
    $label = if ($build.version) { $build.version } else { 'SHA ' + $build.files[0].sha256.Substring(0,10) }
    return "$($build.packageId) ($label)"
}

$matrix = @(
    '<!-- tested-builds:start -->'
    '## Tested builds'
    ''
    'RimWebSort compares the installed fix with its recorded game, framework and target files. For an uninstalled fix it checks the offered version. A match with passing checks earns **Verified**. Live multiplayer has its own result. A changed DLL needs another check even when its version label stays the same.'
    ''
    'The table shows the latest recorded build per fix. Where a mod omits its version, the table shows the first ten digits of the file hash. Each linked manifest includes the full hashes, managed assembly identifiers, evidence and earlier results when available. [How to record a test](tools/README.md).'
    ''
    '| Fix | Target builds | RimWorld | ColonyTogether | Offline | Live |'
    '| --- | --- | --- | --- | --- | --- |'
)
$displayNames = @{}
foreach ($module in $modules) {
    $folder = $module.Name
    $manifest = Join-Path $module.FullName 'compat.json'
    $about = ([xml][IO.File]::ReadAllText((Join-Path $module.FullName 'About/About.xml'))).ModMetaData
    $data = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
    $labelPattern = '\A\S(?:[^\r\n]*\S)?\z'
    $expectedTitle = "[AE-MPCompat] - $($data.mod)"
    if ($data.Contains('feature')) {
        if ($data.feature -isnot [string] -or $data.feature -cnotmatch $labelPattern) {
            throw "Expected a nonempty, single-line feature label for $folder."
        }
        $expectedTitle += " - $($data.feature)"
    }
    if ($data.mod -isnot [string] -or $data.mod -cnotmatch $labelPattern -or $about.name -cne $expectedTitle) {
        throw "Expected '$expectedTitle' for $folder. Keep the Workshop name in mod and the optional suffix in feature."
    }
    if ($displayNames.ContainsKey($expectedTitle)) {
        throw "Duplicate title for $folder and $($displayNames[$expectedTitle]). Give each fix a distinct feature label."
    }
    $displayNames[$expectedTitle] = $folder
    $baseline = $data.testedAgainst
    if (!$baseline -or $data.packageId -ne $about.packageId) { throw "Missing or inconsistent record for $folder" }
    $core = $data.targetKind -ceq "core"
    if ($core) {
        if ($data.workshop -or $baseline.targets.Count -ne 1 -or $baseline.targets[0].workshop -or
            $baseline.targets[0].packageId -ne "Ludeon.RimWorld") {
            throw "Expected a single RimWorld Core target for $folder"
        }
    } elseif ($data.workshop -notmatch '^\d+$' -or @($baseline.targets | Where-Object workshop -eq $data.workshop).Count -ne 1) {
        throw "Expected one primary Workshop target for $folder"
    }
    if (!$baseline.patchFiles.Count -or !$baseline.targets.Count -or $data.compatibilityHistory.Count -gt 24) {
        throw "Missing or oversized evidence for $folder"
    }
    foreach ($row in @($baseline) + @($data.compatibilityHistory)) {
        if (!$row.patchVersion -or !$row.rimworld -or !$row.targets.Count -or
            $row.offline -notin 'pending','passed','failed' -or $row.live -notin 'pending','confirmed','failed') {
            throw "Invalid test record for $folder"
        }
        foreach ($component in @($row.targets) + @($row.colonyTogether | Where-Object { $_ })) {
            if (!$component.packageId -or !$component.files.Count) { throw "Incomplete target record for $folder" }
            foreach ($recordedFile in $component.files) {
                if (!$recordedFile.path -or $recordedFile.sha256 -notmatch '^[a-f0-9]{64}$') { throw "Invalid file record for $folder" }
            }
        }
    }
    if ($folder -ceq $Record) {
        $next = [ordered]@{
            patchVersion=$about.modVersion
            patchFiles=@($baseline.patchFiles | ForEach-Object { Read-BuildFile $module.FullName $_.path -Patch })
            rimworld=[IO.File]::ReadAllText((Join-Path $env:RW_GAME 'Version.txt')).Trim()
        }
        if ($baseline.colonyTogether) {
            $next.colonyTogether = Read-WorkshopBuild $baseline.colonyTogether
            $next.multiplayerApi = if ($HostApi) { $HostApi } else { $baseline.multiplayerApi }
            if ($HostApi -and $next.colonyTogether.files.path -cnotcontains "Compat/Api/Assemblies/RimworldMultiplayer.Api.v$HostApi.dll") {
                throw 'Expected the selected host API in the framework record.'
            }
        }
        $next.targets = @($baseline.targets | ForEach-Object {
            if ($core) {
                Read-CoreBuild $_
            } else {
                $expectedName = if ($_.workshop -eq $data.workshop) { $data.mod }
                Read-WorkshopBuild $_ $expectedName
            }
        })
        if ($baseline.configFiles) {
            $next.configFiles = @($baseline.configFiles | ForEach-Object { Read-BuildFile $module.FullName $_.path -Patch })
        }
        $next.offline = $Offline
        $next.live = $Live
        $next.note = $Note
        if (($next | ConvertTo-Json -Depth 12 -Compress) -cne ($baseline | ConvertTo-Json -Depth 12 -Compress)) {
            if ($data.compatibilityHistory.Count -ge 24) { throw 'Review the history before adding more than 24 records.' }
            $data.compatibilityHistory = @($baseline) + @($data.compatibilityHistory)
            $data.testedAgainst = $baseline = $next
            [IO.File]::WriteAllText($manifest, ($data | ConvertTo-Json -Depth 12).ReplaceLineEndings("`n") + "`n", $utf8)
        }
    }
    if ($about.modVersion -cne $baseline.patchVersion) { throw "Record the current release for $folder" }
    # Editable settings are shipped and checked here. RimWebSort fingerprints binaries and game XML only.
    foreach ($f in @($baseline.patchFiles) + @($baseline.configFiles | Where-Object { $_ })) {
        if ((Read-BuildFile $module.FullName $f.path -Patch).sha256 -ne $f.sha256) { throw "Patch file differs from recorded release for $folder" }
    }
    $targets = ($baseline.targets | ForEach-Object { Format-Component $_ }) -join '<br>'
    $ct = if ($baseline.colonyTogether) { "$($baseline.colonyTogether.version) / API $($baseline.multiplayerApi)" } else { 'XML only' }
    $matrix += "| [$($folder.Substring(9)) $($baseline.patchVersion)]($folder/compat.json) | $targets | $($baseline.rimworld) | $ct | $($baseline.offline) | $($baseline.live) |"
}
$matrix += '<!-- tested-builds:end -->'
$readme = Join-Path $root 'README.md'
$before = [IO.File]::ReadAllText($readme).ReplaceLineEndings("`n")
$pattern = '(?s)<!-- tested-builds:start -->.*?<!-- tested-builds:end -->'
if ([regex]::Matches($before,$pattern).Count -ne 1) { throw 'Expected one generated table in README.md.' }
$after = [regex]::Replace($before,$pattern,{ $matrix -join "`n" })
if ($before -cne $after) {
    if ($Check) { throw 'README matrix is stale.' }
    [IO.File]::WriteAllText($readme,$after,$utf8)
}
Write-Output "Checked $($modules.Count) module records."
