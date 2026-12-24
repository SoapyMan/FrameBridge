# Builds FrameBridge's SteamVR driver on the Steam Frame and installs it into
# ~/.local/share/framebridge/driver/framebridge. Sources go to a temporary
# folder that is removed afterwards. The build runs at idle priority with one
# job: parallel builds starved vrcompositor.
#
#   .\driver\deploy.ps1 -Frame steamos@<frame-ip> [-Register | -Unregister]
#
# -Register adds the driver to SteamVR (vrpathreg adddriver), -Unregister
# takes it away again and deletes it; SteamVR loads or drops it on its next
# start. Nothing in SteamVR's or Steam's own folders changes.
param(
    [Parameter(Mandatory)][string]$Frame,
    [switch]$Register,
    [switch]$Unregister
)
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$target = '$HOME/.local/share/framebridge/driver/framebridge'
$vrpathreg = '/opt/steamvr/bin/vrpathreg.sh'

if ($Unregister) {
    ssh -o BatchMode=yes $Frame "$vrpathreg removedriver $target; rm -rf $target; $vrpathreg show | grep -A3 -i 'external driver'"
    exit $LASTEXITCODE
}

$archive = Join-Path $env:TEMP 'framebridge-driver-src.tar'
if (Test-Path $archive) { Remove-Item $archive }
tar.exe -cf $archive -C $root --exclude=build driver/CMakeLists.txt driver/src driver/framebridge third_party/openvr/openvr_driver.h `
    agent/src/uinput_sink.cpp agent/src/uinput_sink.hpp agent/src/uinput_mouse.cpp agent/src/uinput_mouse.hpp `
    agent/src/key_sink.hpp agent/src/mouse_sink.hpp
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
$dir = '/tmp/framebridge-driver-build'
ssh -o BatchMode=yes $Frame "rm -rf $dir && mkdir -p $dir"
if ($LASTEXITCODE -ne 0) { throw "ssh to $Frame failed" }
scp -q -o BatchMode=yes $archive "${Frame}:$dir/src.tar"
if ($LASTEXITCODE -ne 0) { throw "scp to $Frame failed" }
Remove-Item $archive

$steps = @(
    "cd $dir",
    'tar -xf src.tar',
    'cmake -S driver -B build -G Ninja > build.log',
    'nice -n 19 ionice -c3 cmake --build build -j1 >> build.log || { cat build.log; exit 1; }',
    "mkdir -p $target/bin/linuxarm64",
    "install -m 644 driver/framebridge/driver.vrdrivermanifest $target/",
    "rm -rf $target/resources && cp -r driver/framebridge/resources $target/",
    # A new file renamed over the old one: a vrserver still holding the old
    # module keeps its copy.
    "install -m 755 build/driver_framebridge.so $target/bin/linuxarm64/driver_framebridge.so.new",
    "mv -f $target/bin/linuxarm64/driver_framebridge.so.new $target/bin/linuxarm64/driver_framebridge.so",
    "ls -l $target/bin/linuxarm64"
)
if ($Register) {
    $steps += "$vrpathreg adddriver $target"
    $steps += "$vrpathreg show | grep -A3 -i 'external driver'"
}
$steps += "cd / && rm -rf $dir"
ssh -o BatchMode=yes $Frame ($steps -join ' && ') 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw "driver build on the Frame failed ($LASTEXITCODE)" }
