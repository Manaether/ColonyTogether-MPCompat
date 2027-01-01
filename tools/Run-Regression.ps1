#requires -Version 7.2
[CmdletBinding()]
param([string[]]$Module = @())
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path $PSScriptRoot -Parent
$game = (Resolve-Path -LiteralPath $env:RW_GAME).Path
$ws = (Resolve-Path -LiteralPath $env:RW_WS).Path
# Build and run outside the checkout. ProjectReference can overwrite the release DLL.
$work = [IO.Directory]::CreateTempSubdirectory('mp-regression-').FullName
Write-Host "Disposable files and logs in $work"
$failed = [Collections.Generic.List[string]]::new()
$passed = 0
$prior = @{}
foreach ($key in 'RW_GAME','RW_WS','RW_REPO','RW_COMPAT','ASSIGN_COMPAT_DLL') {
    $prior[$key] = [Environment]::GetEnvironmentVariable($key)
}
Push-Location -LiteralPath $work
try {
    foreach ($folder in Get-ChildItem -LiteralPath $root -Directory) {
        if ($folder.Name -notlike 'MPCompat_*' -and $folder.Name -notin 'tests','lib') { continue }
        foreach ($file in Get-ChildItem -LiteralPath $folder.FullName -Recurse -File) {
            $rel = [IO.Path]::GetRelativePath($root, $file.FullName)
            if ($rel -match '[/\\](obj|bin|\.vs)[/\\]' -or $file.LinkType) { continue }
            $to = Join-Path $work $rel
            [void][IO.Directory]::CreateDirectory((Split-Path $to))
            Copy-Item -LiteralPath $file.FullName -Destination $to
        }
    }
    Copy-Item -LiteralPath "$root/Directory.Build.props" -Destination $work
    $env:RW_COMPAT = $env:RW_REPO = $work
    $env:ASSIGN_COMPAT_DLL = "$work/MPCompat_LfsAssign/Assemblies/MPCompat_LfsAssign.dll"
    $projects = @((Get-Item "$work/tests/Probe.csproj")) + @(Get-ChildItem "$work/MPCompat_*/*Tests/*.csproj" -File)
    $available = @('Shared') + @($projects | ForEach-Object { $_.Directory.Parent.Name -replace '^MPCompat_','' })
    foreach ($m in $Module) { if ($m -notin $available) { throw "No focused project named $m. Use Shared for the common probes." } }
    $modes = @{
        Shared = @('--policies','--achtung','--three-colonies')
        ColonyCleanup = @('--startup','--commands','--admin','--diplomacy')
        CaravanPlanning = @('--ct --seats --drag','--ct --seats --drag-last')
        GiddyUp = @('--mim','--older-api')
        VehicleInteriorFramework = @('--standalone','--startup --standalone','--startup --lfs --stack-gap')
        WalkTheWorld = @('--without-vehicles --without-giddy')
        PawnMotion = @('--desktop','--unknown-build')
    }
    foreach ($project in $projects) {
        $name = if ($project.Directory.Parent.FullName -eq $work) { 'Shared' } else { $project.Directory.Parent.Name.Substring(9) }
        if ($Module.Count -and $name -notin $Module) { continue }
        $env:RW_GAME = $game
        $label = "$name-$($project.BaseName)"
        $log = "$work/$label-build.log"
        dotnet build $project.FullName -c Release -m:1 -nr:false -v:q "-p:RimWorldDir=$game" "-p:HarmonyDll=$ws/2009463077/1.7/Assemblies/0Harmony.dll" *> $log
        if ($LASTEXITCODE) { $failed.Add($log); Write-Warning "Build failed for $label"; Get-Content -LiteralPath $log -Tail 6; continue }
        $dll = Join-Path $project.Directory.FullName "bin/Release/net10.0/$($project.BaseName).dll"
        $upstream = @{ RimCitiesQuestContext='1775170117/RimCities'; TechAdvancing='735268789/TechAdvancing' }
        if ($upstream.ContainsKey($name)) {
            $id,$target = $upstream[$name].Split('/')
            $env:RW_GAME = "$work/game"
            $dest = "$work/game/Mods/${target}_$id/1.7/Assemblies"
            [void][IO.Directory]::CreateDirectory($dest)
            $source = "$ws/$id/1.7/Assemblies/$target.dll"
            if (!(Test-Path -LiteralPath $source)) { $failed.Add("Missing $source"); continue }
            Copy-Item -LiteralPath $source -Destination $dest
        }
        if ($name -in 'GiddyUp','PawnMotion') { Set-Location -LiteralPath $project.Directory.FullName }
        foreach ($mode in @('default') + @($modes[$name] | Where-Object { $_ })) {
            $env:RW_WS = $ws
            if ($mode -eq '--unknown-build') {
                # This negative test requires a different CT module ID. Change only
                # the GUID in an in-memory copy and point this process at scratch.
                $relative = '3825809806/Assemblies/ColonyTogether.Prototype.dll'
                $bytes = [IO.File]::ReadAllBytes("$ws/$relative")
                $reader = [System.Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new($bytes))
                try {
                    $meta = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
                    $idBytes = $meta.GetGuid($meta.GetModuleDefinition().Mvid).ToByteArray()
                } finally { $reader.Dispose() }
                $encoding = [Text.Encoding]::Latin1
                $image = $encoding.GetString($bytes)
                $needle = $encoding.GetString($idBytes)
                $at = $image.IndexOf($needle,[StringComparison]::Ordinal)
                if ($at -lt 0 -or $at -ne $image.LastIndexOf($needle,[StringComparison]::Ordinal)) {
                    throw 'Could not isolate the CT module ID in the test copy.'
                }
                [guid]::NewGuid().ToByteArray().CopyTo($bytes,$at)
                $env:RW_WS = "$work/foreign-build"
                [void][IO.Directory]::CreateDirectory((Split-Path "$env:RW_WS/$relative"))
                [IO.File]::WriteAllBytes("$env:RW_WS/$relative",$bytes)
            }
            $options = @()
            if ($mode -ne 'default') { $options = $mode.Split(' ') }
            if ($project.BaseName -eq 'IconProbe') {
                $options = @("$ws/3846855664/Assemblies/AManaOdyssey.dll","$ws/3864299640/Versions/1.7/Assemblies/UIRethemedGizmos.dll")
            }
            $log = "$work/$label-$mode.log"
            dotnet $dll @options *> $log
            if ($LASTEXITCODE) { $failed.Add($log); Write-Warning "Failed $label $mode"; Get-Content -LiteralPath $log -Tail 6 }
            else { $passed++; Write-Host "PASS $label $mode" }
            Select-String -LiteralPath $log -Pattern '^SKIP(PED)?\b' | ForEach-Object { Write-Warning $_.Line }
        }
        $env:RW_WS = $ws
        Set-Location -LiteralPath $work
    }
} finally {
    Pop-Location
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
}
Write-Host "$passed offline runs passed. Review optional skips in the logs. Live coverage is separate."
if ($failed.Count) { throw ("Failed checks`n" + ($failed -join "`n")) }
