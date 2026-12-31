param(
    [string] $SteamApps = (Join-Path ${env:ProgramFiles(x86)} 'Steam/steamapps'),
    [string] $CompatibilityDll,
    [string] $ArtifactsPath
)

$ErrorActionPreference = 'Stop'
$env:RW_GAME = Join-Path $SteamApps 'common/RimWorld'
$env:RW_WS = Join-Path $SteamApps 'workshop/content/294100'
$harmony = Join-Path $env:RW_WS '2009463077/1.7/Assemblies/0Harmony.dll'
$module = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$buildProperties = @("-p:RimWorldDir=$env:RW_GAME", "-p:HarmonyDll=$harmony")
if ($CompatibilityDll) {
    $env:ASSIGN_COMPAT_DLL = (Resolve-Path $CompatibilityDll).Path
} else {
    $env:ASSIGN_COMPAT_DLL = Join-Path $module 'Assemblies/MPCompat_LfsAssign.dll'
    dotnet build (Join-Path $module 'Source/MPCompat_LfsAssign.csproj') -c Release @buildProperties -v quiet
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
$project = Join-Path $PSScriptRoot 'MPCompat_LfsAssign.Tests.csproj'
if ($ArtifactsPath) {
    $buildProperties += "-p:ArtifactsPath=$ArtifactsPath"
}
dotnet run --project $project -c Release @buildProperties
exit $LASTEXITCODE
