<#
.SYNOPSIS
    Pubblica SuperGrouper come eseguibile autonomo win-x64 (senza runtime richiesto).
.DESCRIPTION
    Script di pubblicazione per SuperGrouper 0.1.0.
    Crea in dist\ un publish self-contained e lo comprime in
    SuperGrouper_0.1.0_Windows_x64.zip.
    Uso:  .\publish.ps1
    Richiede il SDK .NET 10 installato (C:\Program Files\dotnet).
#>
param()

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
$version = "0.1.0"

if (-not (Test-Path $dotnet)) {
    Write-Error "SDK .NET 10 non trovato in $dotnet"
    exit 1
}

Write-Host "=== Publish SuperGrouper $version (win-x64, self-contained) ===" -ForegroundColor Cyan

$publishDir = Join-Path $root "dist\publish"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

& $dotnet publish "$root\src\SuperGrouper\SuperGrouper.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $publishDir `
    --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "Publish fallito."
    exit $LASTEXITCODE
}

# Zip del publish
$zipPath = Join-Path $root "dist\SuperGrouper_${version}_Windows_x64.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host ""
Write-Host "Publish completato." -ForegroundColor Green
Write-Host "Cartella:  $publishDir"
Write-Host "Archivio: $zipPath"