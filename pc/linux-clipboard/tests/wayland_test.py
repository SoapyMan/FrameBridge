#!/usr/bin/env python3
"""framebridge-clipboard against a real Wayland desktop and wl-clipboard, as
another program. Changes the clipboard, so run it on a desktop of its own:

    dbus-run-session kwin_wayland --virtual --no-lockscreen --socket fbtest \\
        --exit-with-session "python3 wayland_test.py <framebridge-clipboard>"
"""
import subprocess, time

from helper_test import Helper


def copy(content, *options):
    subprocess.run(["wl-copy", *options], input=content, check=True, stderr=subprocess.DEVNULL)


def paste(*options):
    return subprocess.run(["wl-paste", "-n", *options], capture_output=True, timeout=5).stdout


helper = Helper()
copy(b"unwatched")
assert helper.next(0.5) is None, "told of a copy unasked"
helper.send(b"W", b"\1")
time.sleep(0.2)
copy("скопировано".encode())
assert helper.next() == (b"T", "скопировано".encode()), "the copy didn't come"
copy(b"password", "--sensitive")
assert helper.next(0.5) is None, "a password came"
helper.send(b"T", "с Frame".encode())
time.sleep(0.3)
assert paste() == "с Frame".encode(), "another text was pasted"
assert helper.next(0.5) is None, "its own text came back"
picture = b"\x89PNG" + bytes(3 << 20)
helper.send(b"P", picture)
time.sleep(0.3)
assert paste("-t", "image/png") == picture, "another picture was pasted"
helper.process.stdin.close()
assert helper.process.wait(2) == 0, "it stays without FrameBridge"
print("ok      helper on wayland")
