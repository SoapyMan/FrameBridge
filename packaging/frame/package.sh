#!/bin/sh
# Makes FrameBridge-<version>-aarch64.AppImage in the current folder from the
# sources around this script. Runs on aarch64 Linux: GitHub's runner
# (.github/workflows/build.yml) or the Frame itself (build.ps1). Installs
# nothing.
#
# The build runs at idle priority with one job, for the Frame: parallel builds
# starved vrcompositor and SteamOS killed it. JOBS raises it elsewhere.
#
# The AppImage runtime is AppImage's type2-runtime, release 20251108, checked
# against its SHA-256 (third_party/README.md).
set -eu
SOURCE=$(cd "$(dirname "$0")/../.." && pwd)
RUNTIME_URL=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-aarch64
RUNTIME_SHA=00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444
VERSION=$(sed -n 's/^project(.* VERSION \([0-9.]*\) .*/\1/p' "$SOURCE/agent/CMakeLists.txt")
NAME=FrameBridge-$VERSION-aarch64.AppImage
OUT=$PWD
[ "$(uname -m)" = aarch64 ] || { echo "needs aarch64, this is $(uname -m)" >&2; exit 1; }
[ -n "$VERSION" ] || { echo "no version in agent/CMakeLists.txt" >&2; exit 1; }

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
cd "$WORK"
for part in agent driver; do
    cmake -S "$SOURCE/$part" -B "build-$part" -G Ninja -DCMAKE_BUILD_TYPE=Release
    nice -n 19 ionice -c3 cmake --build "build-$part" -j"${JOBS:-1}"
done
ctest --test-dir build-agent --output-on-failure

app=AppDir
mkdir -p $app/usr/bin $app/driver/framebridge/bin/linuxarm64 $app/usr/share/doc/framebridge
install -m 755 build-agent/framebridge-agent $app/usr/bin/
install -m 755 build-driver/driver_framebridge.so $app/driver/framebridge/bin/linuxarm64/
cp "$SOURCE/driver/framebridge/driver.vrdrivermanifest" $app/driver/framebridge/
cp -r "$SOURCE/driver/framebridge/resources" $app/driver/framebridge/
install -m 755 "$SOURCE/packaging/frame/AppRun" $app/AppRun
cp "$SOURCE/packaging/frame/framebridge.desktop" "$SOURCE/packaging/framebridge.png" \
    "$SOURCE/packaging/frame/framebridge-battery.service" $app/
echo "$VERSION" > $app/VERSION
cp "$SOURCE/LICENSE" $app/usr/share/doc/framebridge/LICENSE
cp "$SOURCE/third_party/openvr/LICENSE" $app/usr/share/doc/framebridge/LICENSE.openvr
cp "$SOURCE/third_party/wayland-protocols/LICENSE" $app/usr/share/doc/framebridge/LICENSE.wayland-protocols
cp "$SOURCE/third_party/appimage-runtime/LICENSE" $app/usr/share/doc/framebridge/LICENSE.appimage-runtime

curl -fsSL -o runtime "$RUNTIME_URL"
echo "$RUNTIME_SHA  runtime" | sha256sum -c -
nice -n 19 mksquashfs $app app.squashfs -root-owned -noappend -comp zstd -quiet
cat runtime app.squashfs > "$NAME"
chmod 755 "$NAME"

# The libraries it asks for must not be newer than the Frame's.
objdump -T $app/usr/bin/framebridge-agent $app/driver/framebridge/bin/linuxarm64/driver_framebridge.so |
    grep -oE '(GLIBC|GLIBCXX|CXXABI)_[0-9.]+' | sort -Vu | awk -F_ '{ last[$1] = $2 } END { for (n in last) print "needs " n " " last[n] }'
$app/usr/bin/framebridge-agent --version
"./$NAME" --version
mv "$NAME" "$OUT/"
