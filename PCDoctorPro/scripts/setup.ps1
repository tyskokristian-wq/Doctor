#Requires -Version 5.1
<#
.SYNOPSIS
  Verifies build tools and restores NuGet dependencies.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

Write-Host '== PC Doctor Pro setup ==' -ForegroundColor Cyan

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Write-Host 'ERROR: .NET SDK not found. Install .NET 8 SDK (or newer) from https://dotnet.microsoft.com/download' -ForegroundColor Red
    exit 1
}
dotnet --version
$sdks = dotnet --list-sdks
Write-Host ($sdks -join "`n")

Write-Host 'Restoring packages...' -ForegroundColor Cyan
dotnet restore "$root\PCDoctorPro.sln"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host 'Setup complete.' -ForegroundColor Green
