#!/bin/sh
# Run as root by dpkg ("remove") and by rpm ("0"); after updates with
# something else.
case "$1" in remove | 0) ;; *) exit 0 ;; esac
[ -d /run/systemd/system ] || exit 0
systemctl daemon-reload || true
udevadm control --reload || true
udevadm trigger --settle /sys/class/misc/uinput || true
# Nothing is the group's any more, unless the service from the sources is there.
if [ ! -e /etc/systemd/system/framebridge-input.service ] && getent group framebridge-uinput >/dev/null; then
    groupdel framebridge-uinput || true
fi
exit 0
