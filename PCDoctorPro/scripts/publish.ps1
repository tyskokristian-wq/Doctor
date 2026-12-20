#Requires -Version 5.1
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$SelfContained = $true
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $root "artifacts\publish\$Runtime"
$portableZip = Join-Path $root "artifacts\PCDoctorPro-Portable-$Runtime.zip"

Write-Host "== Publishing PC Doctor Pro ($Runtime, self-contained=$SelfContained) ==" -ForegroundColor Cyan
Remove-Item $publishDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

dotnet publish "$root\src\PCDoctorPro.App\PCDoctorPro.App.csproj" -c $Configuration `
    -r $Runtime --self-contained:$SelfContained `
    -o (Join-Path $publishDir 'app') `
    -p:PublishSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet publish "$root\src\PCDoctorPro.Worker\PCDoctorPro.Worker.csproj" -c $Configuration `
    -r $Runtime --self-contained:$SelfContained `
    -o (Join-Path $publishDir 'worker-tmp') `
    -p:PublishSingleFile=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Ship the worker next to the app (required for isolated load tests).
Copy-Item (Join-Path $publishDir 'worker-tmp\PCDoctorPro.Worker.exe') (Join-Path $publishDir 'app') -Force
Remove-Item (Join-Path $publishDir 'worker-tmp') -Recurse -Force

# Verify critical files.
$appExe = Join-Path $publishDir 'app\PCDoctorPro.exe'
$workerExe = Join-Path $publishDir 'app\PCDoctorPro.Worker.exe'
foreach ($f in @($appExe, $workerExe)) {
    if (-not (Test-Path $f)) { Write-Host "ERROR: missing $f" -ForegroundColor Red; exit 1 }
}
Write-Host "Published app: $appExe" -ForegroundColor Green
Write-Host "Published worker: $workerExe" -ForegroundColor Green

# Portable archive.
if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
Compress-Archive -Path (Join-Path $publishDir 'app\*') -DestinationPath $portableZip -CompressionLevel Optimal
Write-Host "Portable archive: $portableZip" -ForegroundColor Green
