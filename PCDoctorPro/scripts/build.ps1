#Requires -Version 5.1
param(
    [string]$Configuration = 'Release',
    [string]$Verbosity = 'minimal'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

Write-Host "== Building PC Doctor Pro ($Configuration) ==" -ForegroundColor Cyan
dotnet build "$root\PCDoctorPro.sln" -c $Configuration --no-restore -v $Verbosity
exit $LASTEXITCODE
