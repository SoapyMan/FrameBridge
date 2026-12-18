# Builds dist\FrameBridge-<version>-setup.exe: the helper published as a
# self-contained win-x64 app (no .NET runtime needed) and the Frame package,
# in a per-user Inno Setup installer.
#
#   .\packaging\windows\build.ps1 [-AppImage dist\FrameBridge-<version>-aarch64.AppImage]
#
# Build the AppImage first (packaging\frame\build.ps1). Needs the .NET 8 SDK
# and Inno Setup 6.
param([string]$AppImage)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$version = (Select-String -Path (Join-Path $root 'agent/CMakeLists.txt') -Pattern 'VERSION (\d+\.\d+\.\d+)').Matches[0].Groups[1].Value
$dist = Join-Path $root 'dist'
if (-not $AppImage) { $AppImage = Join-Path $dist "FrameBridge-$version-aarch64.AppImage" }
if (-not (Test-Path $AppImage)) { throw "no Frame package: $AppImage (packaging\frame\build.ps1 makes it)" }
$AppImage = (Resolve-Path $AppImage).Path

# Published into a temporary folder: a helper started from an earlier
# publish would hold its files.
$publish = Join-Path $env:TEMP 'framebridge-publish'
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish (Join-Path $root 'pc/FrameBridge') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:Version=$version -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Remove-Item (Join-Path $publish '*.pdb') -ErrorAction SilentlyContinue

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found' }
& $iscc /Q "/DVersion=$version" "/DPublishDir=$publish" "/DAppImage=$AppImage" "/DOutputDir=$dist" (Join-Path $PSScriptRoot 'FrameBridge.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }
Remove-Item -Recurse -Force $publish
Get-Item (Join-Path $dist "FrameBridge-$version-setup.exe") | Select-Object Name, Length
