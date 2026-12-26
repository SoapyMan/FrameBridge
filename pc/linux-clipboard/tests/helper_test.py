#!/usr/bin/env python3
"""Two framebridge-clipboards on one X display: what one puts there the other
tells of. Changes the clipboard, so run it on a display of its own:

    env -u WAYLAND_DISPLAY xvfb-run -a python3 helper_test.py <framebridge-clipboard>"""
import select, struct, subprocess, sys, time


class Helper:
    def __init__(self):
        self.process = subprocess.Popen([sys.argv[1]], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        assert self.next()[0] == b"S"

    def send(self, kind, content):
        self.process.stdin.write(kind + struct.pack("<I", len(content)) + content)
        self.process.stdin.flush()

    def next(self, seconds=3):
        if not select.select([self.process.stdout], [], [], seconds)[0]:
            return None
        kind, size = struct.unpack("<cI", self.process.stdout.read(5))
        return kind, self.process.stdout.read(size)


if __name__ == "__main__":
    one, two = Helper(), Helper()
    two.send(b"T", b"unwatched")
    assert one.next(0.4) is None, "told of a copy unasked"
    one.send(b"W", b"\1")
    time.sleep(0.2)
    for text in ("скопировано", "x" * 200000):
        two.send(b"T", text.encode())
        assert one.next() == (b"T", text.encode()), "the copy didn't come"
    assert two.next(0.3) is None, "its own text came back"
    two.send(b"P", b"\x89PNG" + bytes(3 << 20))
    assert one.next(0.5) is None, "a picture came as text"
    one.process.stdin.close()
    assert one.process.wait(2) == 0, "it stays without FrameBridge"
    two.send(b"?", b"")
    assert two.process.wait(2) == 1, "nonsense is taken"
    print("ok      helper")
