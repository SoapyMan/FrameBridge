#!/bin/sh
# Run as root by dpkg ("remove") and by rpm ("0"); before updates with
# something else.
case "$1" in remove | 0) ;; *) exit 0 ;; esac
if [ -d /run/systemd/system ]; then
    systemctl disable --now framebridge-input.socket framebridge-input.service || true
fi
exit 0
