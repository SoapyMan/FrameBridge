#!/bin/sh
# Builds framebridge-input and installs it as a system service; asks for the
# password through sudo when it gets that far. "--remove" takes it away again.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
binary=/usr/local/libexec/framebridge-input
units=/etc/systemd/system
rules=/etc/udev/rules.d/70-framebridge-input.rules
group=framebridge-uinput # see the rules

if [ "${1:-}" = --remove ]; then
    sudo systemctl disable --now framebridge-input.socket framebridge-input.service 2>/dev/null || true
    sudo rm -f "$binary" "$units/framebridge-input.socket" "$units/framebridge-input.service" "$rules"
    sudo systemctl daemon-reload
    sudo udevadm control --reload
    if getent group "$group" >/dev/null; then sudo groupdel "$group"; fi
    echo "framebridge-input is removed."
    exit 0
fi

if ! command -v cmake >/dev/null || ! command -v c++ >/dev/null || ! pkg-config --exists libinput libudev libsystemd; then
    echo "The build needs a compiler, cmake and the headers of libinput and systemd."
    if command -v dnf >/dev/null; then
        sudo dnf install cmake gcc-c++ pkgconf-pkg-config libinput-devel systemd-devel
    elif command -v apt-get >/dev/null; then
        sudo apt-get install cmake g++ pkg-config libinput-dev libudev-dev libsystemd-dev
    elif command -v pacman >/dev/null; then
        sudo pacman -S --needed cmake gcc pkgconf libinput systemd-libs
    else
        exit 1
    fi
fi

build=$(mktemp -d)
trap 'rm -rf "$build"' EXIT
cmake -S "$here" -B "$build" -DCMAKE_BUILD_TYPE=Release >/dev/null
cmake --build "$build"
sed "s|@BINARY@|$binary|" "$here/framebridge-input.service.in" > "$build/framebridge-input.service"
sudo install -D -m 755 "$build/framebridge-input" "$binary"
sudo install -m 644 "$here/framebridge-input.socket" "$build/framebridge-input.service" "$units/"
sudo install -D -m 644 "$here/70-framebridge-input.rules" "$rules"
if ! getent group "$group" >/dev/null; then sudo groupadd --system "$group"; fi
sudo modprobe uinput || true
sudo udevadm control --reload
# The rights that other rules gave the desktop's user keep ours from counting;
# udev gives those anew.
if command -v setfacl >/dev/null; then sudo setfacl -b /dev/uinput || true; fi
sudo udevadm trigger --settle /sys/class/misc/uinput || true
sudo systemctl daemon-reload
sudo systemctl stop framebridge-input.service
sudo systemctl enable framebridge-input.socket
sudo systemctl restart framebridge-input.socket
echo "framebridge-input is installed."
