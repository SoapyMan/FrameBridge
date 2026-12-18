# Builds FrameBridge-<version>-aarch64.AppImage: framebridge-agent and the
# SteamVR driver, built on the Steam Frame itself, with AppRun's installer.
# The sources go to a temporary folder on the Frame that is removed
# afterwards; the AppImage comes back to dist\ here. Nothing is installed.
#
#   .\packaging\frame\build.ps1 -Frame steamos@<frame-ip>
#
# The build runs at idle priority with one job: parallel builds starved
# vrcompositor and SteamOS killed it. The AppImage runtime is AppImage's
# type2-runtime, release 20251108, checked against its SHA-256
# (third_party/appimage-runtime/README.md).
param([Parameter(Mandatory)][string]$Frame)
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$version = (Select-String -Path (Join-Path $root 'agent/CMakeLists.txt') -Pattern 'VERSION (\d+\.\d+\.\d+)').Matches[0].Groups[1].Value
$name = "FrameBridge-$version-aarch64.AppImage"
$runtimeUrl = 'https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-aarch64'
$runtimeSha = '00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444'

$archive = Join-Path $env:TEMP 'framebridge-appimage-src.tar'
if (Test-Path $archive) { Remove-Item $archive }
tar.exe -cf $archive -C $root --exclude=build protocol agent/CMakeLists.txt agent/src agent/tests `
    third_party/openvr/openvr.h third_party/appimage-runtime driver/CMakeLists.txt driver/src driver/framebridge `
    packaging/frame/AppRun packaging/frame/framebridge.desktop packaging/framebridge.png LICENSE
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }

$dir = '/tmp/framebridge-appimage-build'
ssh -o BatchMode=yes $Frame "rm -rf $dir && mkdir -p $dir"
if ($LASTEXITCODE -ne 0) { throw "ssh to $Frame failed" }
scp -q -o BatchMode=yes $archive "${Frame}:$dir/src.tar"
if ($LASTEXITCODE -ne 0) { throw "scp to $Frame failed" }
Remove-Item $archive

$app = 'AppDir'
$steps = @(
    "cd $dir",
    'tar -xf src.tar',
    'cmake -S agent -B build-agent -G Ninja -DCMAKE_BUILD_TYPE=Release > build.log',
    'nice -n 19 ionice -c3 cmake --build build-agent -j1 >> build.log || { cat build.log; exit 1; }',
    'ctest --test-dir build-agent --output-on-failure',
    'cmake -S driver -B build-driver -G Ninja -DCMAKE_BUILD_TYPE=Release >> build.log',
    'nice -n 19 ionice -c3 cmake --build build-driver -j1 >> build.log || { cat build.log; exit 1; }',
    "mkdir -p $app/usr/bin $app/driver/framebridge/bin/linuxarm64 $app/usr/share/doc/framebridge",
    "install -m 755 build-agent/framebridge-agent $app/usr/bin/",
    "install -m 755 build-driver/driver_framebridge.so $app/driver/framebridge/bin/linuxarm64/",
    "cp driver/framebridge/driver.vrdrivermanifest $app/driver/framebridge/",
    "cp -r driver/framebridge/resources $app/driver/framebridge/",
    "install -m 755 packaging/frame/AppRun $app/AppRun",
    "cp packaging/frame/framebridge.desktop packaging/framebridge.png $app/",
    "echo $version > $app/VERSION",
    "cp LICENSE $app/usr/share/doc/framebridge/LICENSE",
    "cp third_party/appimage-runtime/LICENSE $app/usr/share/doc/framebridge/LICENSE.appimage-runtime",
    "curl -fsSL -o runtime $runtimeUrl",
    "echo '$runtimeSha  runtime' | sha256sum -c -",
    "nice -n 19 mksquashfs $app app.squashfs -root-owned -noappend -comp zstd -quiet",
    "cat runtime app.squashfs > $name && chmod 755 $name",
    "./$name --version",
    "./$name --status"
)
ssh -o BatchMode=yes $Frame ($steps -join ' && ') 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { ssh -o BatchMode=yes $Frame "rm -rf $dir"; throw "AppImage build on the Frame failed ($LASTEXITCODE)" }
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
scp -q -o BatchMode=yes "${Frame}:$dir/$name" (Join-Path $dist $name)
$copied = $LASTEXITCODE
ssh -o BatchMode=yes $Frame "rm -rf $dir"
if ($copied -ne 0) { throw 'scp back failed' }
Get-Item (Join-Path $dist $name) | Select-Object Name, Length
