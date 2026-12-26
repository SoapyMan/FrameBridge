#!/usr/bin/env python3
"""Checks framebridge-input on a virtual keyboard with a mouse of its own: no
real device is touched and nothing is typed into programs.

    python3 service_test.py <path to framebridge-input>

Needs the rights to /dev/uinput and /dev/input/event* (group "input")."""
import fcntl, glob, os, signal, socket, struct, subprocess, sys, tempfile, time

WATCH, CAPTURE, ALIVE, RETURN = 1, 2, 3, 4
HELLO, HOTKEY, CAPTURED, KEY, MOTION, BUTTON, WHEEL = range(101, 108)
CTRL, SUPER = 1, 8
LEFTCTRL, LEFTMETA, A, B, K, LEFT = 29, 125, 30, 48, 37, 0x110
EVIOCGRAB = 0x40044590


class Room:
    """A device, the service and a program connected to it."""

    def __init__(self, program, *options):
        self.name = f"framebridge-input-test-{os.getpid()}-{time.monotonic_ns()}"
        self.uinput = os.open("/dev/uinput", os.O_WRONLY)
        for kind in (0, 1, 2):
            fcntl.ioctl(self.uinput, 0x40045564, kind)
        for key in [*range(1, 128), LEFT, LEFT + 1]:
            fcntl.ioctl(self.uinput, 0x40045565, key)
        for axis in (0, 1, 8):
            fcntl.ioctl(self.uinput, 0x40045566, axis)
        fcntl.ioctl(self.uinput, 0x405C5503, struct.pack("HHHH80sI", 6, 1, 1, 1, self.name.encode(), 0))
        fcntl.ioctl(self.uinput, 0x5501)
        self.folder = tempfile.TemporaryDirectory()
        path = self.folder.name + "/socket"
        time.sleep(0.6)  # udev
        self.node = next(p for p in glob.glob("/dev/input/event*")
                         if open(f"/sys/class/input/{os.path.basename(p)}/device/name").read().strip() == self.name)
        self.service = subprocess.Popen([program, "--test", path, self.name, *options])
        while not os.path.exists(path):
            time.sleep(0.01)
        self.path = path
        self.program = self.connect()
        assert self.next()[0] == HELLO
        time.sleep(0.4)  # it opens the devices once someone connects

    def connect(self):
        program = socket.socket(socket.AF_UNIX, socket.SOCK_SEQPACKET)
        program.connect(self.path)
        program.settimeout(1)
        return program

    def close(self):
        self.program.close()
        self.service.kill()
        self.service.wait()
        fcntl.ioctl(self.uinput, 0x5502)
        os.close(self.uinput)
        self.folder.cleanup()

    def emit(self, *events):
        for kind, code, value in events:
            os.write(self.uinput, struct.pack("qqHHi", 0, 0, kind, code, value) + struct.pack("qqHHi", 0, 0, 0, 0, 0))

    def press(self, *codes):
        self.emit(*((1, code, 1) for code in codes))

    def release(self, *codes):
        self.emit(*((1, code, 0) for code in codes))

    def say(self, kind, a=0, b=0):
        self.program.send(struct.pack("Iiii", kind, a, b, 0))

    def next(self, wait=1.0):
        self.program.settimeout(wait)
        try:
            data = self.program.recv(16)
        except TimeoutError:
            return None
        return struct.unpack("Iiii", data)[:3] if data else ("closed",)

    def all(self, wait=0.15):
        got = []
        while (one := self.next(wait)) is not None:
            got.append(one)
            if one == ("closed",):
                break
        return got

    def free(self):
        """Whether the desktop would get this device's events."""
        fd = os.open(self.node, os.O_RDONLY)
        try:
            fcntl.ioctl(fd, EVIOCGRAB, 1)
            fcntl.ioctl(fd, EVIOCGRAB, 0)
            return True
        except OSError:
            return False
        finally:
            os.close(fd)

    def capture(self, what=3):
        self.say(CAPTURE, what)
        same((CAPTURED, what, 0), self.next())


def same(expected, got):
    if expected != got:
        raise AssertionError(f"expected {expected}, got {got}")


def nothing_before_capture(room):
    room.press(A), room.release(A)
    room.emit((2, 0, 40))
    same([], room.all())
    same(True, room.free())


def hotkey(room):
    # No Alt with a function key: the kernel takes that itself and switches
    # the console away from the running desktop.
    room.say(WATCH, CTRL | SUPER, K)
    room.say(WATCH, 0, A)  # typing isn't a hotkey
    room.say(WATCH, 4, B)
    room.all(0.05)
    room.press(LEFTCTRL, LEFTMETA, K), room.release(K, LEFTMETA, LEFTCTRL)
    room.press(LEFTCTRL, K), room.release(K, LEFTCTRL)
    room.press(A), room.release(A)
    room.press(42, B), room.release(B, 42)
    same([(HOTKEY, CTRL | SUPER, K)], room.all())


def everything_while_capturing(room):
    room.capture()
    same(False, room.free())
    room.press(LEFTCTRL, A), room.release(A, LEFTCTRL)
    same([(KEY, LEFTCTRL, 1), (KEY, A, 1), (KEY, A, 0), (KEY, LEFTCTRL, 0)], room.all())
    room.press(LEFT), room.release(LEFT)
    same([(BUTTON, LEFT, 1), (BUTTON, LEFT, 0)], room.all())
    room.emit((2, 8, 1))
    same([(WHEEL, 120, 0)], room.all())
    for _ in range(20):
        room.emit((2, 0, 5), (2, 1, -5))
        time.sleep(0.002)
    moves = room.all()
    same({MOTION}, {kind for kind, *_ in moves})
    assert sum(a for _, a, _ in moves) > 0 > sum(b for *_, b in moves)
    room.say(CAPTURE, 0)
    same((CAPTURED, 0, 0), room.next())
    time.sleep(0.1)
    same(True, room.free())
    room.press(A), room.release(A)
    same([], room.all())


def waits_for_release(room):
    room.press(LEFTCTRL)
    room.say(CAPTURE, 3)
    same(None, room.next(0.3))
    same(True, room.free())
    room.release(LEFTCTRL)
    same((CAPTURED, 3, 0), room.next())
    same([], room.all())


def releases_at_end(room):
    room.capture()
    room.press(A, LEFT)
    same([(KEY, A, 1), (BUTTON, LEFT, 1)], room.all())
    room.say(CAPTURE, 0)
    same({(KEY, A, 0), (BUTTON, LEFT, 0), (CAPTURED, 0, 0)}, set(room.all()))
    same(False, room.free())  # its release isn't for the desktop
    room.release(A, LEFT)
    same([], room.all())
    same(True, room.free())


def silence(room):
    room.capture()
    for _ in range(6):
        time.sleep(0.5)
        room.say(ALIVE)
    same(False, room.free())
    same((CAPTURED, 0, 2), room.next(3.5))
    time.sleep(0.1)
    same(True, room.free())


def program_ends(room):
    room.capture()
    room.program.close()
    time.sleep(0.2)
    same(True, room.free())
    room.program = room.connect()  # and another can come
    same(HELLO, room.next()[0])
    time.sleep(2.5)
    room.program.close()
    same(0, room.service.wait(5))  # left alone, it exits


def service_dies(room):
    room.capture()
    room.service.send_signal(signal.SIGKILL)
    room.service.wait()
    same(True, room.free())


def refused(room):
    for _ in range(5):  # nor when it asks again at once
        room.say(CAPTURE, 3)
        same((CAPTURED, 0, 1), room.next())
        same(True, room.free())


def one_program(room):
    second = room.connect()
    same(b"", second.recv(16))
    room.capture()


def main(program):
    failed = 0
    if len(sys.argv) > 2:  # one test, in a process of its own
        room = Room(program, *(["refuse"] if sys.argv[2] == "refused" else []))
        try:
            globals()[sys.argv[2]](room)
        finally:
            room.close()
        return 0
    tests = [nothing_before_capture, hotkey, everything_while_capturing, waits_for_release, releases_at_end,
             silence, program_ends, service_dies, refused, one_program]
    runs = [subprocess.Popen([sys.executable, __file__, program, test.__name__], stdout=subprocess.PIPE,
                             stderr=subprocess.STDOUT, text=True) for test in tests]
    for test, run in zip(tests, runs):
        output, _ = run.communicate(timeout=40)
        failed += run.returncode != 0
        print("ok     " if run.returncode == 0 else "FAILED ", test.__name__.replace("_", " "))
        if run.returncode:
            print(output)
    return failed


if __name__ == "__main__":
    sys.exit(main(os.path.abspath(sys.argv[1])))
