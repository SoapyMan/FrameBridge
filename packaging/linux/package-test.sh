#!/bin/sh
# Installs a package, looks whether everything in it can run, and removes it
# again. For a computer or container that may be changed: needs root.
#
#   package-test.sh <FrameBridge-….rpm | FrameBridge-….deb>
set -eu
package=$(readlink -f "$1")
fail() { echo "FAILED: $*" >&2; exit 1; }
say() { echo "ok  $*"; }
booted() { [ -d /run/systemd/system ]; }

case "$package" in
    *.deb) apt-get install -qy "$package" ;;
    *.rpm) dnf install -qy "$package" ;;
    *) fail "neither .rpm nor .deb" ;;
esac
[ "$(framebridge --help 2>&1)" = "usage: FrameBridge [--setup]" ] || fail "framebridge: $(framebridge --help 2>&1)"
say "FrameBridge starts"
for program in /usr/lib/framebridge/FrameBridge /usr/lib/framebridge/framebridge-clipboard /usr/libexec/framebridge-input; do
    ! ldd "$program" | grep "not found" || fail "$program lacks libraries"
done
say "every library is there"
ls /usr/lib/framebridge/frame/FrameBridge-*-aarch64.AppImage >/dev/null || fail "no package for the Frame"
getent group framebridge-uinput >/dev/null || fail "no group"
say "the package for the Frame and the group are there"
if booted; then
    systemctl is-active framebridge-input.socket >/dev/null || fail "nothing listens"
    python3 -c '
import socket
s = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET); s.settimeout(5); s.connect("/run/framebridge-input.sock")
try: s.recv(64)
except (TimeoutError, ConnectionResetError): pass' # it turns away whoever isn't at the computer
    state=$(systemctl show -P ExecMainStatus framebridge-input.service)
    [ -n "$(systemctl show -P InvocationID framebridge-input.service)" ] || fail "the service didn't start"
    if [ "$state" = 0 ]; then
        say "the capture service starts"
    elif [ "$state" = 226 ] && systemd-detect-virt --quiet --container; then
        say "(not checked: this container has no sandbox for the capture service)"
    else
        journalctl -u framebridge-input.service --no-pager | tail -20
        fail "the service ended with $state"
    fi
fi

case "$package" in
    *.deb) apt-get purge -qy framebridge ;;
    *.rpm) dnf remove -qy framebridge ;;
esac
left=$(ls -d /usr/lib/framebridge /usr/bin/framebridge /usr/libexec/framebridge-input /usr/lib/systemd/system/framebridge-input.* \
    /etc/systemd/system/*/framebridge-input.* /usr/share/applications/framebridge.desktop 2>/dev/null || true)
[ -z "$left" ] || fail "left behind: $left"
if booted; then
    [ ! -e /run/framebridge-input.sock ] || ! systemctl is-active framebridge-input.socket >/dev/null || fail "it still listens"
    ! getent group framebridge-uinput >/dev/null || fail "the group is left"
fi
say "removed with nothing left"
