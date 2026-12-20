<#
.SYNOPSIS
    Compila SuperGrouper in configurazione Debug o Release.
.DESCRIPTION
    Script di build per SuperGrouper 0.1.0.
    Uso:  .\build.ps1 [-Configuration Debug|Release]
    Richiede il SDK .NET 10 installato (C:\Program Files\dotnet).
#>
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dotnet = "C:\Program Files\dotnet\dotnet.exe"

if (-not (Test-Path $dotnet)) {
    Write-Error "SDK .NET 10 non trovato in $dotnet"
    exit 1
}

Write-Host "=== Build SuperGrouper 0.1.0 ($Configuration) ===" -ForegroundColor Cyan

& $dotnet build "$root\SuperGrouper.slnx" -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "Build fallita."
    exit $LASTEXITCODE
}

Write-Host ""
Write-Host "Build completata." -ForegroundColor Green
Write-Host "Eseguibile: src\SuperGrouper\bin\$Configuration\net10.0-windows\SuperGrouper.exe"