# Starts IRON-Man-Env from source. Works with a normal .NET 8 SDK on PATH or with
# the workspace-local SDK used while this project was built.
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$toolRoot = Split-Path $projectRoot -Parent
$localDotnet = Join-Path $toolRoot '.tools\dotnet\dotnet.exe'

if (Test-Path -LiteralPath $localDotnet) {
    $dotnet = $localDotnet
    $env:DOTNET_ROOT = Split-Path $localDotnet -Parent
    $env:DOTNET_CLI_HOME = Join-Path $projectRoot '.tools\dotnet-home'
    $env:TEMP = Join-Path $projectRoot '.tools\tmp'
    $env:TMP = $env:TEMP
    $env:NUGET_PACKAGES = Join-Path $projectRoot '.tools\nuget'
    $env:APPDATA = Join-Path $projectRoot '.tools\appdata\Roaming'
    $env:LOCALAPPDATA = Join-Path $projectRoot '.tools\appdata\Local'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    # Keep generated settings inside the workspace when using the workspace-local SDK.
    if ([string]::IsNullOrWhiteSpace($env:IRON_MAN_ENV_DATA_DIR)) {
        $env:IRON_MAN_ENV_DATA_DIR = Join-Path $projectRoot '.tools\source-run-data'
    }
    foreach ($dir in @($env:DOTNET_CLI_HOME, $env:TEMP, $env:NUGET_PACKAGES, $env:APPDATA, $env:LOCALAPPDATA)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
}
else {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $cmd) {
        throw 'The .NET 8 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0 or run the portable build instead.'
    }
    $dotnet = $cmd.Source
}

$project = Join-Path $projectRoot 'src\IronManEnv\IronManEnv.csproj'
Write-Host "Starting IRON-Man-Env from source..."
Write-Host "Project: $project"
Write-Host "The first source run: open Settings and click 'Download / prepare local model' if the header says the speech model is not ready."
if (-not [string]::IsNullOrWhiteSpace($env:IRON_MAN_ENV_DATA_DIR)) {
    Write-Host "Source-run data directory: $env:IRON_MAN_ENV_DATA_DIR"
}
& $dotnet run --project $project --configuration Release
exit $LASTEXITCODE
