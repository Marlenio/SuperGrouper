<#
.SYNOPSIS
    Publishes SuperGrouper for win-x64 in two variants:
    self-contained (no runtime required) and framework-dependent (requires .NET 10 Desktop Runtime).
.DESCRIPTION
    Publish script for SuperGrouper 0.2.4.0.
    Creates in dist\:
      - publish\ + SuperGrouper_0.2.4.0_Windows_x64.zip (self-contained)
      - publish_no_runtime\ + SuperGrouper_0.2.4.0_Windows_x64_no_runtime.zip (framework-dependent)
      - SuperGrouper_0.2.4.0_Source.zip (sources, excluding dist/bin/obj)
    Usage:  .\publish.ps1
    Requires the .NET 10 SDK installed (C:\Program Files\dotnet).
#>
param()

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }
if (-not (Get-Command $dotnet -ErrorAction SilentlyContinue)) {
    Write-Error ".NET 10 SDK not found. Install .NET 10 or add dotnet to PATH."
    exit 1
}

# Read the version from the project file so the script cannot drift from the assembly metadata.
[xml]$projectXml = Get-Content (Join-Path $root "src\SuperGrouper\SuperGrouper.csproj") -Raw
$version = $projectXml.Project.PropertyGroup.Version
if ([string]::IsNullOrWhiteSpace($version)) {
    Write-Error "Unable to read Version from SuperGrouper.csproj."
    exit 1
}

Write-Host "=== Publish SuperGrouper $version (win-x64, self-contained) ===" -ForegroundColor Cyan

if (Get-Process SuperGrouper -ErrorAction SilentlyContinue) {
    Write-Error "SuperGrouper is running. Close the application before publishing."
    exit 1
}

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
    Write-Error "Publish failed."
    exit $LASTEXITCODE
}

# Publish zip
$zipPath = Join-Path $root "dist\SuperGrouper_${version}_Windows_x64.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

# Publish without runtime (framework-dependent: requires .NET 10 Desktop Runtime on the target PC)
$publishNoRtDir = Join-Path $root "dist\publish_no_runtime"
if (Test-Path $publishNoRtDir) { Remove-Item $publishNoRtDir -Recurse -Force }

& $dotnet publish "$root\src\SuperGrouper\SuperGrouper.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -o $publishNoRtDir `
    --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "Publish (without runtime) failed."
    exit $LASTEXITCODE
}

$zipNoRtPath = Join-Path $root "dist\SuperGrouper_${version}_Windows_x64_no_runtime.zip"
if (Test-Path $zipNoRtPath) { Remove-Item $zipNoRtPath -Force }
Compress-Archive -Path "$publishNoRtDir\*" -DestinationPath $zipNoRtPath -CompressionLevel Optimal

# Sources zip (repository root, excluding dist, bin, obj and .git)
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
Write-Host "Publish completed." -ForegroundColor Green
Write-Host "Self-contained:  $publishDir"
Write-Host "                 $zipPath"
Write-Host "Without runtime: $publishNoRtDir"
Write-Host "                 $zipNoRtPath"
Write-Host "Sources:         $srcZipPath"