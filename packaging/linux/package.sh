#!/bin/sh
# Makes FrameBridge-<version>-x86_64.rpm and FrameBridge-<version>-amd64.deb in
# the current folder from the sources around this script, with .NET and the
# Frame's AppImage inside. Installs nothing.
#
#   package.sh <FrameBridge-<version>-aarch64.AppImage>
#
# Runs on x86_64 Linux with the .NET 8 SDK, cmake, a C++ compiler and the
# headers the README lists; makes the packages it has the tools for: rpmbuild,
# and dpkg-deb with dpkg-shlibdeps. The programs ask for the C library of the
# system they are built on or newer, so releases come from GitHub's Ubuntu
# (.github/workflows/build.yml).
set -eu
umask 022
HERE=$(cd "$(dirname "$0")" && pwd)
SOURCE=$(cd "$HERE/../.." && pwd)
OUT=$PWD
VERSION=$(sed -n 's/^project(.* VERSION \([0-9.]*\) .*/\1/p' "$SOURCE/agent/CMakeLists.txt")
[ "$(uname -m)" = x86_64 ] || { echo "needs x86_64, this is $(uname -m)" >&2; exit 1; }
[ -n "$VERSION" ] || { echo "no version in agent/CMakeLists.txt" >&2; exit 1; }
[ -f "${1:-}" ] || { echo "usage: $0 <the Frame's AppImage>" >&2; exit 64; }
APPIMAGE=$(readlink -f "$1")
case "$(basename "$APPIMAGE")" in
    "FrameBridge-$VERSION-aarch64.AppImage") ;;
    *) echo "$APPIMAGE isn't of version $VERSION" >&2; exit 1 ;;
esac

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
cd "$WORK"
for part in input clipboard; do
    cmake -S "$SOURCE/pc/linux-$part" -B "build-$part" -DCMAKE_BUILD_TYPE=Release
    cmake --build "build-$part" -j"${JOBS:-2}"
done
dotnet publish "$SOURCE/pc/FrameBridge.Linux" -c Release -r linux-x64 --self-contained \
    -p:PublishSingleFile=true -p:DebugType=none "-p:Version=$VERSION" --artifacts-path "$WORK/dotnet" -o "$WORK/publish"

# --- the files as they are on the user's computer ------------------------------
root=$WORK/root
app=$root/usr/lib/framebridge
doc=$root/usr/share/doc/framebridge
put() { install -D -m "$1" "$2" "$3"; } # mode, from, to
put 755 publish/FrameBridge "$app/FrameBridge"
put 755 build-clipboard/framebridge-clipboard "$app/framebridge-clipboard"
put 755 "$APPIMAGE" "$app/frame/$(basename "$APPIMAGE")"
put 755 build-input/framebridge-input "$root/usr/libexec/framebridge-input"
strip "$app/framebridge-clipboard" "$root/usr/libexec/framebridge-input" # not FrameBridge: its .NET is behind the ELF part
mkdir -p "$root/usr/bin"
ln -s ../lib/framebridge/FrameBridge "$root/usr/bin/framebridge"

input=$SOURCE/pc/linux-input
sed "s|@BINARY@|/usr/libexec/framebridge-input|" "$input/framebridge-input.service.in" > framebridge-input.service
put 644 framebridge-input.service "$root/usr/lib/systemd/system/framebridge-input.service"
put 644 "$input/framebridge-input.socket" "$root/usr/lib/systemd/system/framebridge-input.socket"
put 644 "$input/70-framebridge-input.rules" "$root/usr/lib/udev/rules.d/70-framebridge-input.rules"
put 644 "$HERE/sysusers.conf" "$root/usr/lib/sysusers.d/framebridge.conf"

put 644 "$HERE/framebridge.desktop" "$root/usr/share/applications/framebridge.desktop"
put 644 "$HERE/../framebridge.png" "$root/usr/share/icons/hicolor/256x256/apps/framebridge.png"

put 644 "$SOURCE/LICENSE" "$doc/copyright" # Debian's name for it
put 644 "$SOURCE/third_party/roboto/LICENSE" "$doc/LICENSE.roboto"
put 644 "$SOURCE/third_party/wayland-protocols/LICENSE" "$doc/LICENSE.wayland-protocols"
runtime=$(find "${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.linux-x64" -mindepth 1 -maxdepth 1 -name '8.*' | sort -V | tail -1)
put 644 "$runtime/LICENSE.TXT" "$doc/LICENSE.dotnet"
put 644 "$runtime/THIRD-PARTY-NOTICES.TXT" "$doc/THIRD-PARTY-NOTICES.dotnet"

# --- the packages ----------------------------------------------------------------
if command -v rpmbuild >/dev/null; then
    rpmbuild -bb --quiet --target x86_64 --define "_topdir $WORK/rpm" --define "version_ $VERSION" \
        --define "root_ $root" --define "scripts_ $HERE" "$HERE/framebridge.spec"
    mv rpm/RPMS/x86_64/*.rpm "$OUT/FrameBridge-$VERSION-x86_64.rpm"
else
    echo "no rpmbuild: no .rpm" >&2
fi
if command -v dpkg-deb >/dev/null && command -v dpkg-shlibdeps >/dev/null; then
    # It reads the libraries the programs need from the system of the build.
    mkdir -p debian "$root/DEBIAN"
    printf 'Source: framebridge\n\nPackage: framebridge\nArchitecture: amd64\n' > debian/control
    libraries=$(dpkg-shlibdeps -O "$root/usr/libexec/framebridge-input" "$app/framebridge-clipboard" "$app/FrameBridge" |
        sed -n 's/^shlibs:Depends=//p')
    [ -n "$libraries" ] || { echo "dpkg-shlibdeps found no libraries" >&2; exit 1; }
    sed -e "s|@VERSION@|$VERSION|" -e "s|@LIBRARIES@|$libraries|" -e "s|@SIZE@|$(du -sk "$root/usr" | cut -f1)|" \
        "$HERE/control.in" > "$root/DEBIAN/control"
    put 755 "$HERE/after-install.sh" "$root/DEBIAN/postinst"
    put 755 "$HERE/before-remove.sh" "$root/DEBIAN/prerm"
    put 755 "$HERE/after-remove.sh" "$root/DEBIAN/postrm"
    dpkg-deb --root-owner-group -Zxz --build "$root" "$OUT/FrameBridge-$VERSION-amd64.deb"
else
    echo "no dpkg-deb or dpkg-shlibdeps: no .deb" >&2
fi
