"""Checks framebridge-agent on the Frame end to end over ssh, typing nothing.

Starts two agents with `--keys none` (keys go nowhere): A sends key frames
and sets the Frame clipboard to a random marker, B watches the clipboard and
must report the marker. This overwrites the Frame's clipboard once.

    python tools/agent_probe.py steamos@<frame-ip>
"""
import os
import queue
import secrets
import struct
import subprocess
import sys
import threading
import time

AGENT = "~/.local/bin/framebridge-agent"
KEY, HEARTBEAT, RELEASE_ALL, MOUSE_MOVE, MOUSE_WHEEL, MOUSE_BUTTON = 1, 2, 3, 4, 5, 6
CLIPBOARD, SETTINGS, STATUS = 10, 12, 30


def frame(kind, payload=b""):
    return struct.pack("<BI", kind, len(payload)) + payload


class Agent:
    def __init__(self, host, name):
        self.name = name
        self.process = subprocess.Popen(
            ["ssh", "-T", "-o", "BatchMode=yes", host, AGENT + " --keys none --mouse none"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        self.frames = queue.Queue()
        self.process.stdin.write(b"FRAMEBRIDGE 2\n")
        self.process.stdin.flush()
        line = self.process.stdout.readline()
        if not line.startswith(b"OK 2 "):
            raise SystemExit(f"{name}: bad handshake {line!r}: {self.process.stderr.read()!r}")
        print(f"{name}: {line.decode().strip()}")
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        stream = self.process.stdout
        while header := stream.read(5):
            kind, length = struct.unpack("<BI", header)
            self.frames.put((kind, stream.read(length)))

    def send(self, data):
        self.process.stdin.write(data)
        self.process.stdin.flush()

    def wait_for(self, kind, seconds):
        deadline = time.time() + seconds
        while time.time() < deadline:
            try:
                got, payload = self.frames.get(timeout=0.1)
            except queue.Empty:
                continue
            if got == STATUS:
                print(f"{self.name} status: {payload[1:].decode()}")
            if got == kind:
                return payload
        return None

    def close(self):
        self.process.stdin.close()
        self.process.wait(5)
        return self.process.stderr.read().decode()


def main():
    if len(sys.argv) < 2:
        sys.exit("usage: agent_probe.py steamos@<frame-ip>")
    host = sys.argv[1]
    a = Agent(host, "A")
    b = Agent(host, "B")
    a.send(frame(SETTINGS, b"clipboard=both\n"))
    b.send(frame(SETTINGS, b"clipboard=both\n"))
    if a.wait_for(HEARTBEAT, 2) is None:
        raise SystemExit("A sent no heartbeat")
    for code, value in ((42, 1), (30, 1), (30, 0), (42, 0)):  # Shift+A into the null sink
        a.send(frame(KEY, struct.pack("<HB", code, value)))
    a.send(frame(MOUSE_MOVE, struct.pack("<hh", -4, 7)))  # into the null mouse
    a.send(frame(MOUSE_BUTTON, struct.pack("<HB", 0x110, 1)))
    a.send(frame(MOUSE_WHEEL, struct.pack("<hh", 120, 0)))
    a.send(frame(RELEASE_ALL))
    marker = "framebridge probe " + secrets.token_hex(4) + " Привет"
    time.sleep(0.5)
    a.send(frame(CLIPBOARD, struct.pack("<Q", 1) + marker.encode()))
    deadline = time.time() + 5
    ok = False
    while time.time() < deadline and not ok:
        payload = b.wait_for(CLIPBOARD, deadline - time.time())
        ok = payload is not None and payload[8:].decode() == marker
    print("clipboard round trip:", "OK" if ok else "FAILED")
    a_log = a.close()
    mouse_ok = "mouse goes to none" in a_log
    print("mouse frames:", "OK" if mouse_ok else "FAILED")
    ok = ok and mouse_ok
    print("A log:", a_log.strip().replace("\n", " | "))
    print("B log:", b.close().strip().replace("\n", " | "))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
