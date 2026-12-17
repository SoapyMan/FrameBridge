# Builds fk-remote-agent on the Steam Frame itself and installs it as
# ~/.local/bin/fk-remote-agent. The sources go to a temporary folder on the
# Frame, which is removed afterwards: no source checkout stays there.
#
#   .\remote\agent\deploy.ps1 -Frame steamos@192.168.1.195
#
# Needs key-based ssh (no password prompts) and, on the Frame, the compiler,
# cmake, ninja and the libxcb headers that SteamOS on the Frame ships.
param(
    [string]$Frame = 'steamos@192.168.1.195',
    [switch]$NoInstall,
    [switch]$SelfTest
)
# Native tools report through exit codes; Windows PowerShell 5.1 would turn
# their stderr lines into errors under 'Stop'.
$ErrorActionPreference = 'Continue'
$remote = Split-Path -Parent $PSScriptRoot   # ...\remote
$archive = Join-Path $env:TEMP 'fk-remote-agent-src.tar'
if (Test-Path $archive) { Remove-Item $archive }
# Only the agent and the shared protocol: nothing else from the repository.
# OpenVR's header comes from Full Keyboard's vendored copy, kept at the same
# relative place so agent/CMakeLists.txt finds it.
tar.exe -cf $archive -C (Split-Path -Parent $remote) --exclude=build remote/protocol remote/agent/CMakeLists.txt remote/agent/src remote/agent/tests third_party/openvr/openvr.h
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }

$dir = '/tmp/fk-remote-agent-build'
ssh -o BatchMode=yes $Frame "rm -rf $dir && mkdir -p $dir"
if ($LASTEXITCODE -ne 0) { throw "ssh to $Frame failed" }
scp -q -o BatchMode=yes $archive "${Frame}:$dir/src.tar"
if ($LASTEXITCODE -ne 0) { throw "scp to $Frame failed" }
Remove-Item $archive

$steps = @(
    "cd $dir",
    'tar -xf src.tar',
    'cmake -S remote/agent -B build -G Ninja -DCMAKE_INSTALL_PREFIX=$HOME/.local > build.log',
    'nice -n 19 ionice -c3 cmake --build build -j1 >> build.log || { cat build.log; exit 1; }',
    'ctest --test-dir build --output-on-failure'
)
if ($SelfTest) { $steps += './build/fk-remote-agent --self-test' }
if (-not $NoInstall) {
    # A new file renamed over the old one: an agent still running keeps its
    # copy, where writing into the running file would fail ("text file busy").
    $steps += 'install -D -m 755 build/fk-remote-agent $HOME/.local/bin/fk-remote-agent.new'
    $steps += 'mv -f $HOME/.local/bin/fk-remote-agent.new $HOME/.local/bin/fk-remote-agent'
    $steps += '$HOME/.local/bin/fk-remote-agent --version'
}
$steps += "cd / && rm -rf $dir"
ssh -o BatchMode=yes $Frame ($steps -join ' && ') 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw "build on the Frame failed ($LASTEXITCODE)" }
