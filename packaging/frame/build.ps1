# Builds FrameBridge-<version>-aarch64.AppImage: framebridge-agent and the
# SteamVR driver, built on the Steam Frame itself, with AppRun's installer.
# The sources go to a temporary folder on the Frame that is removed
# afterwards; the AppImage comes back to dist\ here. Nothing is installed.
#
#   .\packaging\frame\build.ps1 -Frame steamos@<frame-ip>
#
# package.sh does the work, at idle priority with one job. Releases come from
# GitHub (.github/workflows/build.yml), which runs the same script.
param([Parameter(Mandatory)][string]$Frame)
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$version = (Select-String -Path (Join-Path $root 'agent/CMakeLists.txt') -Pattern 'VERSION (\d+\.\d+\.\d+)').Matches[0].Groups[1].Value
$name = "FrameBridge-$version-aarch64.AppImage"

$archive = Join-Path $env:TEMP 'framebridge-appimage-src.tar'
if (Test-Path $archive) { Remove-Item $archive }
tar.exe -cf $archive -C $root --exclude=build protocol agent/CMakeLists.txt agent/src agent/tests `
    third_party/openvr third_party/appimage-runtime third_party/wayland-protocols driver/CMakeLists.txt driver/src driver/framebridge `
    packaging/frame/AppRun packaging/frame/package.sh packaging/frame/framebridge.desktop packaging/frame/framebridge-battery.service packaging/framebridge.png LICENSE
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }

$dir = '/tmp/framebridge-appimage-build'
ssh -o BatchMode=yes $Frame "rm -rf $dir && mkdir -p $dir"
if ($LASTEXITCODE -ne 0) { throw "ssh to $Frame failed" }
scp -q -o BatchMode=yes $archive "${Frame}:$dir/src.tar"
if ($LASTEXITCODE -ne 0) { throw "scp to $Frame failed" }
Remove-Item $archive

ssh -o BatchMode=yes $Frame "cd $dir && tar -xf src.tar && sh packaging/frame/package.sh && ./$name --status" 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { ssh -o BatchMode=yes $Frame "rm -rf $dir"; throw "AppImage build on the Frame failed ($LASTEXITCODE)" }
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
scp -q -o BatchMode=yes "${Frame}:$dir/$name" (Join-Path $dist $name)
$copied = $LASTEXITCODE
ssh -o BatchMode=yes $Frame "rm -rf $dir"
if ($copied -ne 0) { throw 'scp back failed' }
Get-Item (Join-Path $dist $name) | Select-Object Name, Length
