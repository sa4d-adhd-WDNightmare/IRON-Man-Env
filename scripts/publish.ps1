<#
.SYNOPSIS
    Builds the self-contained portable IRON-Man-Env ZIP for Windows x64.

.DESCRIPTION
    Output: dist\IRON-Man-Env-<Version>-win-x64.zip
    The ZIP contains the app, its .NET runtime, the local Whisper model when available,
    README.md and docs\. Source code is never copied into the portable package.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1 -ModelPath ..\.tools\iron-man-env\models\ggml-base.bin

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1 -Version 0.1.0 -RemoveExtractedAfterZip
#>
[CmdletBinding()]
param(
    [string]$Version = '0.1.0',
    [string]$Runtime = 'win-x64',
    [string]$Configuration = 'Release',
    [string]$ModelPath = '',
    [switch]$RemoveExtractedAfterZip
)

. (Join-Path $PSScriptRoot 'common.ps1')

$dist = Join-Path $script:RepoRoot 'dist'
$appName = 'IRON-Man-Env-win-x64'
$appDir = Join-Path $dist $appName
$zip = Join-Path $dist "IRON-Man-Env-$Version-win-x64.zip"
$project = Join-Path $script:RepoRoot 'src\IronManEnv\IronManEnv.csproj'
New-Item -ItemType Directory -Force -Path $dist | Out-Null

if ([string]::IsNullOrWhiteSpace($ModelPath)) {
    if (-not [string]::IsNullOrWhiteSpace($env:IRON_MAN_ENV_MODEL_PATH)) {
        $ModelPath = $env:IRON_MAN_ENV_MODEL_PATH
    }
    elseif ($script:UsingLocalDotnet) {
        $ModelPath = Join-Path $script:LocalCacheRoot 'models\ggml-base.bin'
    }
}

Write-Host "Publishing $appName ($Configuration / $Runtime)..." -ForegroundColor Cyan
& $script:Dotnet publish $project --configuration $Configuration --runtime $Runtime --self-contained true --output $appDir --nologo --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not [string]::IsNullOrWhiteSpace($ModelPath) -and (Test-Path -LiteralPath $ModelPath)) {
    $modelsDir = Join-Path $appDir 'models'
    New-Item -ItemType Directory -Force -Path $modelsDir | Out-Null
    Copy-Item -LiteralPath $ModelPath -Destination (Join-Path $modelsDir 'ggml-base.bin') -Force
    Write-Host "Bundled model: $ModelPath"
}
else {
    Write-Warning 'No local ggml-base.bin was found. The portable build will require Settings > Download / prepare local model on first voice use.'
}

# The portable guide should match the repository copy.
Copy-Item -LiteralPath (Join-Path $script:RepoRoot 'README.md') -Destination (Join-Path $appDir 'README.md') -Force
foreach ($doc in @('dev-explanation.html', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md', 'LICENSE')) {
    Copy-Item -LiteralPath (Join-Path $script:RepoRoot $doc) -Destination (Join-Path $appDir $doc) -Force
}
$appDocs = Join-Path $appDir 'docs'
if (Test-Path -LiteralPath $appDocs) { Remove-Item -LiteralPath $appDocs -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $script:RepoRoot 'docs') -Destination $appDocs -Recurse -Force

if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Push-Location $dist
try {
    $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
    if ($tar) {
        & $tar.Source -a -c -f $zip $appName
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    else {
        Compress-Archive -Path (Join-Path $dist $appName) -DestinationPath $zip -CompressionLevel Optimal
    }
}
finally {
    Pop-Location
}

$hash = Get-FileHash -Algorithm SHA256 -LiteralPath $zip
$sums = Join-Path $dist 'SHA256SUMS.txt'
$existing = @()
if (Test-Path -LiteralPath $sums) {
    $existing = Get-Content -LiteralPath $sums | Where-Object { $_ -notmatch [regex]::Escape((Split-Path $zip -Leaf)) -and -not [string]::IsNullOrWhiteSpace($_) }
}
@($existing + ("{0}  {1}" -f $hash.Hash, (Split-Path $zip -Leaf)) | Sort-Object) | Set-Content -LiteralPath $sums -Encoding ASCII
Write-Host "Created: $zip" -ForegroundColor Green
Write-Host "Size   : $([math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)) MB"
Write-Host "SHA256 : $($hash.Hash)"

if ($RemoveExtractedAfterZip) {
    $resolved = (Resolve-Path -LiteralPath $appDir).Path
    if ($resolved -eq (Join-Path $dist $appName)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
        Write-Host 'Removed the extracted staging folder; the ZIP is the only portable artifact.'
    }
}
