#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Runs the IRON-Man-Env Core unit tests with the repo-local .NET 8 SDK.

.DESCRIPTION
    The workspace's user profile is read-only for dotnet/NuGet/MSBuild, so this script points
    DOTNET_CLI_HOME, TEMP/TMP, NUGET_PACKAGES, APPDATA and LOCALAPPDATA at writable folders under
    <repo>\.tools and builds into <repo>\.tools\qa-artifacts. That keeps the run independent of
    the main bin/obj folders other agents may be building at the same time. No admin rights,
    network access to anything besides NuGet, GUI automation or microphone are required.

    By default only tests in namespace IronManEnv.Tests.Core (our QA-owned suite) are executed.
    Pass -Filter to run something else, or -NoBuild to skip compiling (after a previous run).

.EXAMPLE
    pwsh -NoProfile -File scripts\test-core.ps1

.EXAMPLE
    pwsh -NoProfile -File scripts\test-core.ps1 -Filter "FullyQualifiedName~LayoutMath"

.EXAMPLE
    pwsh -NoProfile -File scripts\test-core.ps1 -Dotnet C:\path\to\dotnet.exe
#>
[CmdletBinding()]
param(
    [string]$Filter = 'FullyQualifiedName~IronManEnv.Tests.Core',
    [switch]$NoBuild,
    [string]$Dotnet = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$testProject = Join-Path $repoRoot 'tests\IronManEnv.Tests\IronManEnv.Tests.csproj'
if (-not (Test-Path -LiteralPath $testProject)) { throw "Test project not found: $testProject" }

# Locate dotnet: explicit -Dotnet, then the sibling workspace toolchain, then PATH.
if ([string]::IsNullOrWhiteSpace($Dotnet)) {
    $candidates = @(
        (Join-Path $repoRoot '..\.tools\dotnet\dotnet.exe'),
        (Join-Path $repoRoot '.tools\dotnet\dotnet.exe')
    )
    $Dotnet = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $Dotnet) {
        $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
        if ($onPath) { $Dotnet = $onPath.Source }
    }
}
if ([string]::IsNullOrWhiteSpace($Dotnet) -or -not (Test-Path -LiteralPath $Dotnet)) {
    throw 'dotnet.exe was not found. Pass -Dotnet <path-to-dotnet.exe>.'
}
$Dotnet = (Resolve-Path -LiteralPath $Dotnet).Path

# Writable, repo-local caches. Never touch the real user profile.
$toolsDir = Join-Path $repoRoot '.tools'
$dirs = [ordered]@{
    DOTNET_CLI_HOME = Join-Path $toolsDir 'dotnet-home'
    TEMP            = Join-Path $toolsDir 'tmp'
    NUGET_PACKAGES  = Join-Path $toolsDir 'nuget'
    APPDATA         = Join-Path $toolsDir 'appdata\Roaming'
    LOCALAPPDATA    = Join-Path $toolsDir 'appdata\Local'
}
foreach ($dir in $dirs.Values) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$env:DOTNET_CLI_HOME = $dirs.DOTNET_CLI_HOME
$env:TEMP = $dirs.TEMP
$env:TMP = $dirs.TEMP
$env:NUGET_PACKAGES = $dirs.NUGET_PACKAGES
$env:APPDATA = $dirs.APPDATA
$env:LOCALAPPDATA = $dirs.LOCALAPPDATA
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$artifacts = Join-Path $toolsDir 'qa-artifacts'

$dotnetArgs = @(
    'test', $testProject,
    '--nologo',
    '--artifacts-path', $artifacts,
    '-p:UseSharedCompilation=false',
    '--filter', $Filter,
    '--logger', 'console;verbosity=normal'
)
if ($NoBuild) { $dotnetArgs += '--no-build' }

Write-Host "dotnet : $Dotnet" -ForegroundColor DarkGray
Write-Host "filter : $Filter" -ForegroundColor DarkGray
Write-Host "artifacts: $artifacts" -ForegroundColor DarkGray

Push-Location $repoRoot
try {
    & $Dotnet @dotnetArgs
    $exitCode = $LASTEXITCODE
}
finally {
    Pop-Location
}

if ($exitCode -ne 0) {
    Write-Host "Core tests FAILED (exit code $exitCode)." -ForegroundColor Red
}
else {
    Write-Host 'Core tests passed.' -ForegroundColor Green
}
exit $exitCode
