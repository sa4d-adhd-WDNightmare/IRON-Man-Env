# Starts IRON-Man-Env from source. Works with a normal .NET 8 SDK on PATH or with
# the workspace-local SDK used while this project was built.
. (Join-Path $PSScriptRoot 'common.ps1')

# Use the external workspace cache as app data when the local SDK is used, so the cached
# local Whisper model is immediately available to the source run.
if ($script:UsingLocalDotnet -and [string]::IsNullOrWhiteSpace($env:IRON_MAN_ENV_DATA_DIR)) {
    $env:IRON_MAN_ENV_DATA_DIR = $script:LocalCacheRoot
    New-Item -ItemType Directory -Force -Path $env:IRON_MAN_ENV_DATA_DIR | Out-Null
}

$project = Join-Path $script:RepoRoot 'src\IronManEnv\IronManEnv.csproj'
Write-Host "Starting IRON-Man-Env from source..."
Write-Host "Project: $project"
Write-Host "The first source run: open Settings and click 'Download / prepare local model' if the header says the speech model is not ready."
if (-not [string]::IsNullOrWhiteSpace($env:IRON_MAN_ENV_DATA_DIR)) {
    Write-Host "Source-run data directory: $env:IRON_MAN_ENV_DATA_DIR"
}
& $script:Dotnet run --project $project --configuration Release
exit $LASTEXITCODE
