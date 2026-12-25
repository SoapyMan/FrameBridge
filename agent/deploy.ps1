# Builds framebridge-agent on the Steam Frame itself and installs it as
# ~/.local/bin/framebridge-agent. The sources go to a temporary folder on the
# Frame, which is removed afterwards: no source checkout stays there.
#
#   .\agent\deploy.ps1 -Frame steamos@<frame-ip>
#
# Needs key-based ssh (no password prompts) and, on the Frame, the compiler,
# cmake, ninja and the libxcb and Wayland headers that SteamOS on the Frame ships.
param(
    [Parameter(Mandatory)][string]$Frame,
    [switch]$NoInstall,
    [switch]$SelfTest
)
# Native tools report through exit codes; Windows PowerShell 5.1 would turn
# their stderr lines into errors under 'Stop'.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot   # the repository
$archive = Join-Path $env:TEMP 'framebridge-agent-src.tar'
if (Test-Path $archive) { Remove-Item $archive }
# Only the agent, the shared protocol, OpenVR's header and Wayland's protocol: nothing else from
# the repository.
tar.exe -cf $archive -C $root --exclude=build protocol agent/CMakeLists.txt agent/src agent/tests third_party/openvr/openvr.h third_party/wayland-protocols
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }

$dir = '/tmp/framebridge-agent-build'
ssh -o BatchMode=yes $Frame "rm -rf $dir && mkdir -p $dir"
if ($LASTEXITCODE -ne 0) { throw "ssh to $Frame failed" }
scp -q -o BatchMode=yes $archive "${Frame}:$dir/src.tar"
if ($LASTEXITCODE -ne 0) { throw "scp to $Frame failed" }
Remove-Item $archive

$steps = @(
    "cd $dir",
    'tar -xf src.tar',
    'cmake -S agent -B build -G Ninja -DCMAKE_INSTALL_PREFIX=$HOME/.local > build.log',
    'nice -n 19 ionice -c3 cmake --build build -j1 >> build.log || { cat build.log; exit 1; }',
    'ctest --test-dir build --output-on-failure'
)
if ($SelfTest) { $steps += './build/framebridge-agent --self-test' }
if (-not $NoInstall) {
    # A new file renamed over the old one: an agent still running keeps its
    # copy, where writing into the running file would fail ("text file busy").
    $steps += 'install -D -m 755 build/framebridge-agent $HOME/.local/bin/framebridge-agent.new'
    $steps += 'mv -f $HOME/.local/bin/framebridge-agent.new $HOME/.local/bin/framebridge-agent'
    $steps += '$HOME/.local/bin/framebridge-agent --version'
}
$steps += "cd / && rm -rf $dir"
ssh -o BatchMode=yes $Frame ($steps -join ' && ') 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw "build on the Frame failed ($LASTEXITCODE)" }
