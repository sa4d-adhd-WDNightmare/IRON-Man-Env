param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $DotnetArguments
)

# Developer helper for this workspace. It keeps SDK/NuGet scratch state inside the
# project so building does not depend on the Windows user-profile ACLs.
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$toolRoot = Split-Path $projectRoot -Parent
$dotnet = Join-Path $toolRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $cmd) { throw "Could not find dotnet. Install the .NET 8 SDK or run from the prepared workspace." }
    $dotnet = $cmd.Source
}

$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.tools\dotnet-home'
$env:TEMP = Join-Path $projectRoot '.tools\tmp'
$env:TMP = $env:TEMP
$env:NUGET_PACKAGES = Join-Path $projectRoot '.tools\nuget'
$env:APPDATA = Join-Path $projectRoot '.tools\appdata\Roaming'
$env:LOCALAPPDATA = Join-Path $projectRoot '.tools\appdata\Local'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
foreach ($p in @($env:DOTNET_CLI_HOME, $env:TEMP, $env:NUGET_PACKAGES, $env:APPDATA, $env:LOCALAPPDATA)) {
    New-Item -ItemType Directory -Force -Path $p | Out-Null
}

& $dotnet @DotnetArguments
exit $LASTEXITCODE
