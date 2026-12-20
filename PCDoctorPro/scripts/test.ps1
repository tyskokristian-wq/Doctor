#Requires -Version 5.1
<#
.SYNOPSIS
  Runs SAFE automated tests only. Live hardware tests (Category=LiveHardware)
  are excluded: run them explicitly on a physical machine.
#>
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$results = Join-Path $root 'artifacts\TestResults'
New-Item -ItemType Directory -Force -Path $results | Out-Null

Write-Host '== Running safe automated tests ==' -ForegroundColor Cyan
dotnet test "$root\PCDoctorPro.sln" -c $Configuration --no-build `
    --filter 'Category!=LiveHardware' `
    --results-directory $results `
    --logger 'console;verbosity=normal'
exit $LASTEXITCODE
