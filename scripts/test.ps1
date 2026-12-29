<#
.SYNOPSIS
    Runs the IRON-Man-Env test suite with the available .NET 8 SDK.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test.ps1 -Filter "FullyQualifiedName~IronManEnv.Tests.Core"
#>
[CmdletBinding()]
param(
    [string]$Filter = '',
    [string]$Configuration = 'Release',
    [switch]$NoBuild
)

. (Join-Path $PSScriptRoot 'common.ps1')

$testProject = Join-Path $script:RepoRoot 'tests\IronManEnv.Tests\IronManEnv.Tests.csproj'
if (-not (Test-Path -LiteralPath $testProject)) { throw "Test project not found: $testProject" }

$argsList = @('test', $testProject, '--configuration', $Configuration, '--nologo', '--verbosity', 'minimal')
if (-not [string]::IsNullOrWhiteSpace($Filter)) { $argsList += @('--filter', $Filter) }
if ($NoBuild) { $argsList += '--no-build' }

Write-Host "dotnet: $script:Dotnet" -ForegroundColor DarkGray
Write-Host "tests : $testProject" -ForegroundColor DarkGray
Push-Location $script:RepoRoot
try {
    & $script:Dotnet @argsList
    $exitCode = $LASTEXITCODE
}
finally {
    Pop-Location
}
exit $exitCode
