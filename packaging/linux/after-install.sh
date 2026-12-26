#!/bin/sh
# Run as root by dpkg ("configure <version before, if any>") and by rpm
# ("1" for the first installation, "2" for an update).
[ "$1" = configure ] || [ "$1" -ge 1 ] 2>/dev/null || exit 0
systemd-sysusers framebridge.conf || true
[ -d /run/systemd/system ] || exit 0 # a container, or an image being made

if [ -e /etc/systemd/system/framebridge-input.service ]; then
    echo "framebridge: the capture service installed from the sources stays in use." >&2
    echo "framebridge: pc/linux-input/install.sh --remove takes it away; install this package again after that." >&2
fi
if command -v modprobe >/dev/null; then modprobe uinput || true; fi
udevadm control --reload || true
# The rights that other rules gave the desktop's user keep ours from counting;
# udev gives those anew.
if command -v setfacl >/dev/null; then setfacl -b /dev/uinput || true; fi
udevadm trigger --settle /sys/class/misc/uinput || true
systemctl daemon-reload || true
if [ "$1$2" = configure ] || [ "$1" = 1 ]; then
    systemctl enable framebridge-input.socket || true
fi
# The new program, from the next time it is asked for; not if the user has
# switched it off.
systemctl stop framebridge-input.service || true
if systemctl --quiet is-enabled framebridge-input.socket; then
    systemctl restart framebridge-input.socket || true
fi
exit 0
