<#
.SYNOPSIS
    Pubblica SuperGrouper per win-x64 in due varianti:
    self-contained (senza runtime richiesto) e framework-dependent (richiede .NET 10 Desktop Runtime).
.DESCRIPTION
    Script di pubblicazione per SuperGrouper 0.1.0.
    Crea in dist\:
      - publish\ + SuperGrouper_0.1.0_Windows_x64.zip (self-contained)
      - publish_no_runtime\ + SuperGrouper_0.1.0_Windows_x64_no_runtime.zip (framework-dependent)
      - SuperGrouper_0.1.0_Source.zip (sorgenti, esclusi dist/bin/obj)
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

# Publish senza runtime (framework-dependent: richiede .NET 10 Desktop Runtime sul PC di destinazione)
$publishNoRtDir = Join-Path $root "dist\publish_no_runtime"
if (Test-Path $publishNoRtDir) { Remove-Item $publishNoRtDir -Recurse -Force }

& $dotnet publish "$root\src\SuperGrouper\SuperGrouper.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -o $publishNoRtDir `
    --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "Publish (senza runtime) fallito."
    exit $LASTEXITCODE
}

$zipNoRtPath = Join-Path $root "dist\SuperGrouper_${version}_Windows_x64_no_runtime.zip"
if (Test-Path $zipNoRtPath) { Remove-Item $zipNoRtPath -Force }
Compress-Archive -Path "$publishNoRtDir\*" -DestinationPath $zipNoRtPath -CompressionLevel Optimal

# Zip dei sorgenti (root del repository, esclusi dist, bin, obj e .git)
$srcZipPath = Join-Path $root "dist\SuperGrouper_${version}_Source.zip"
if (Test-Path $srcZipPath) { Remove-Item $srcZipPath -Force }
$staging = Join-Path $env:TEMP "SuperGrouper_src_${version}_$(Get-Date -Format 'yyyyMMddHHmmss')"
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    Get-ChildItem $root | Where-Object { $_.Name -notin @("dist", "bin", "obj", ".git") } |
        Copy-Item -Destination $staging -Recurse -Force
    Get-ChildItem $staging -Recurse -Directory | Where-Object { $_.Name -in @("bin", "obj") } |
        Remove-Item -Recurse -Force
    Compress-Archive -Path "$staging\*" -DestinationPath $srcZipPath -CompressionLevel Optimal
} finally {
    Remove-Item $staging -Recurse -Force
}

Write-Host ""
Write-Host "Publish completato." -ForegroundColor Green
Write-Host "Self-contained:  $publishDir"
Write-Host "                 $zipPath"
Write-Host "Senza runtime:   $publishNoRtDir"
Write-Host "                 $zipNoRtPath"
Write-Host "Sorgenti:        $srcZipPath"