#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Runs the Core tests in an isolated harness that compiles ONLY src\IronManEnv\Core\*.cs.

.DESCRIPTION
    Fallback for when the main test project cannot compile because another agent is mid-edit in
    Audio/, Workspace/, UI/, Persistence/ or App/. It generates a throw-away test project under
    .tools\qa-core-harness (git-ignored), links the Core sources and tests\IronManEnv.Tests\Core
    and nothing else. No production file is modified. Package versions mirror
    tests\IronManEnv.Tests\IronManEnv.Tests.csproj; keep them in sync if that file changes.

    Uses the same writable repo-local caches as scripts\test-core.ps1. No admin rights needed.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test-core-isolated.ps1
#>
[CmdletBinding()]
param(
    [string]$Filter = 'FullyQualifiedName~IronManEnv.Tests.Core',
    [string]$Dotnet = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$coreDir = Join-Path $repoRoot 'src\IronManEnv\Core'
$testDir = Join-Path $repoRoot 'tests\IronManEnv.Tests\Core'
if (-not (Test-Path -LiteralPath $coreDir)) { throw "Core sources not found: $coreDir" }
if (-not (Test-Path -LiteralPath $testDir)) { throw "Core tests not found: $testDir" }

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

$harnessDir = Join-Path $toolsDir 'qa-core-harness'
New-Item -ItemType Directory -Force -Path $harnessDir | Out-Null
$harnessProject = Join-Path $harnessDir 'IronManEnv.CoreTests.csproj'

# Only compile the Core sources + the QA-owned Core tests. Paths are relative to the harness csproj.
$projectXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <AssemblyName>IronManEnv.CoreTests</AssemblyName>
    <RootNamespace>IronManEnv.Tests</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="..\..\src\IronManEnv\Core\*.cs" Link="Core\%(Filename)%(Extension)" />
    <Compile Include="..\..\tests\IronManEnv.Tests\Core\*.cs" Link="CoreTests\%(Filename)%(Extension)" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.13.0" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="4.0.2" />
  </ItemGroup>
</Project>
'@
Set-Content -LiteralPath $harnessProject -Value $projectXml -Encoding UTF8

$artifacts = Join-Path $toolsDir 'qa-artifacts-core'
$dotnetArgs = @(
    'test', $harnessProject,
    '--nologo',
    '--artifacts-path', $artifacts,
    '-p:UseSharedCompilation=false',
    '--filter', $Filter,
    '--logger', 'console;verbosity=normal'
)

Write-Host "dotnet : $Dotnet" -ForegroundColor DarkGray
Write-Host "harness: $harnessProject (Core sources only)" -ForegroundColor DarkGray
Write-Host "filter : $Filter" -ForegroundColor DarkGray

Push-Location $repoRoot
try {
    & $Dotnet @dotnetArgs
    $exitCode = $LASTEXITCODE
}
finally {
    Pop-Location
}

if ($exitCode -ne 0) {
    Write-Host "Isolated Core tests FAILED (exit code $exitCode)." -ForegroundColor Red
}
else {
    Write-Host 'Isolated Core tests passed.' -ForegroundColor Green
}
exit $exitCode
