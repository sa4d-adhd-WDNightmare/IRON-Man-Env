# Shared PowerShell setup for the other scripts in this folder.
# Dot-source it:  . "$PSScriptRoot\common.ps1"
#
# On a normal development machine it simply uses the .NET 8 SDK found on PATH.
# In the prepared workspace where IRON-Man-Env was built, the SDK lives in the sibling
# `../.tools/dotnet` folder and the normal user-profile caches are not writable. In that case
# this helper points every SDK/NuGet cache at `../.tools/iron-man-env`, outside the repository,
# so build artifacts never pollute the source tree.

$ErrorActionPreference = 'Stop'
$script:RepoRoot = Split-Path $PSScriptRoot -Parent
$script:WorkspaceTools = $null
$script:LocalDotnet = $null
$script:UsingLocalDotnet = $false

# Prefer a prepared workspace SDK. Look in the sibling `..\.tools` first, then in
# ancestors, so an extracted copy of this repository placed anywhere inside the
# prepared workspace can use the same SDK and cache.
$searchDir = Split-Path $script:RepoRoot -Parent
for ($depth = 0; $depth -lt 5 -and -not [string]::IsNullOrWhiteSpace($searchDir); $depth++) {
    $candidateTools = Join-Path $searchDir '.tools'
    $candidateDotnet = Join-Path $candidateTools 'dotnet\dotnet.exe'
    if (Test-Path -LiteralPath $candidateDotnet) {
        $script:WorkspaceTools = $candidateTools
        $script:LocalDotnet = $candidateDotnet
        $script:UsingLocalDotnet = $true
        break
    }
    $parentDir = Split-Path $searchDir -Parent
    if ([string]::IsNullOrWhiteSpace($parentDir) -or $parentDir -eq $searchDir) { break }
    $searchDir = $parentDir
}
$script:LocalCacheRoot = $null

if ($script:UsingLocalDotnet) {
    $script:Dotnet = (Resolve-Path -LiteralPath $script:LocalDotnet).Path
    $script:LocalCacheRoot = Join-Path $script:WorkspaceTools 'iron-man-env'
    $env:DOTNET_ROOT = Split-Path $script:Dotnet -Parent
    $env:DOTNET_CLI_HOME = Join-Path $script:LocalCacheRoot 'dotnet-home'
    $env:TEMP = Join-Path $script:LocalCacheRoot 'tmp'
    $env:TMP = $env:TEMP
    $env:NUGET_PACKAGES = Join-Path $script:LocalCacheRoot 'nuget'
    $env:APPDATA = Join-Path $script:LocalCacheRoot 'appdata\Roaming'
    $env:LOCALAPPDATA = Join-Path $script:LocalCacheRoot 'appdata\Local'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    foreach ($dir in @($env:DOTNET_CLI_HOME, $env:TEMP, $env:NUGET_PACKAGES, $env:APPDATA, $env:LOCALAPPDATA)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
}
else {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $cmd) {
        throw 'The .NET 8 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0 or run the portable build instead.'
    }
    $script:Dotnet = $cmd.Source
}
