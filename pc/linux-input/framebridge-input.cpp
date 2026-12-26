// framebridge-input: takes the keyboard and the pointer from the Linux desktop
// for FrameBridge. Reading input devices needs rights that a user's programs
// don't have, and shouldn't: with them any program sees every password typed.
// So this small service has them alone, and gives FrameBridge only
//   - that one of its hotkeys was pressed (Ctrl, Alt or Super with a key),
//   - what is typed and moved while it captures. The desktop gets nothing of
//     that then, so nobody can listen in unnoticed.
// It serves the user at the computer, not while the screen is locked, and
// gives everything back when the program goes away or falls silent. Should
// the service itself die, the kernel does.
//
// systemd starts it when FrameBridge connects; it exits when left alone.
// Nothing it reads is ever logged.
#include "input_protocol.h"

#include <algorithm>
#include <cerrno>
#include <chrono>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <iostream>
#include <libinput.h>
#include <libudev.h>
#include <linux/input.h>
#include <linux/uinput.h>
#include <map>
#include <poll.h>
#include <set>
#include <string>
#include <sys/ioctl.h>
#include <sys/socket.h>
#include <sys/un.h>
#include <systemd/sd-bus.h>
#include <systemd/sd-daemon.h>
#include <systemd/sd-login.h>
#include <unistd.h>
#include <vector>

namespace {

using Clock = std::chrono::steady_clock;
using std::chrono::milliseconds;

constexpr const char* return_device_name = "FrameBridge media keys";

// What a program may have typed for the desktop: with letters it could take
// the keyboard and pass everything on, and nobody would notice.
bool may_return(int code) {
    return (code >= KEY_MUTE && code <= KEY_VOLUMEUP) || (code >= KEY_NEXTSONG && code <= KEY_STOPCD) ||
           code == KEY_BRIGHTNESSDOWN || code == KEY_BRIGHTNESSUP || code == KEY_MICMUTE ||
           (code >= KEY_KBDILLUMTOGGLE && code <= KEY_KBDILLUMUP);
}

int modifier(int code) {
    switch (code) {
    case KEY_LEFTCTRL:
    case KEY_RIGHTCTRL:
        return FBI_CTRL;
    case KEY_LEFTALT:
    case KEY_RIGHTALT:
        return FBI_ALT;
    case KEY_LEFTSHIFT:
    case KEY_RIGHTSHIFT:
        return FBI_SHIFT;
    case KEY_LEFTMETA:
    case KEY_RIGHTMETA:
        return FBI_SUPER;
    default:
        return 0;
    }
}

struct Device {
    std::string path;
    bool keyboard{}, pointer{};
    bool grabbed{};
    // A device that is both, such as a gaming mouse's receiver, goes with the pointer.
    bool wanted(int what) const { return what & (pointer ? FBI_POINTER : FBI_KEYBOARD); }
};

template <std::size_t N> bool bit(const unsigned char (&bits)[N], int number) {
    return static_cast<std::size_t>(number / 8) < N && (bits[number / 8] >> (number % 8) & 1);
}

class Service {
  public:
    // `only`: for the tests, the one device used; `refuse` then stands for
    // the check of the user.
    Service(int listener, std::string only, bool refuse)
        : listener_(listener), only_(std::move(only)), refuse_(refuse) {
        static const libinput_interface interface{
            [](const char* path, int flags, void* data) { return static_cast<Service*>(data)->open(path, flags); },
            [](int fd, void* data) {
                static_cast<Service*>(data)->devices_.erase(fd);
                ::close(fd);
            }};
        udev_ = udev_new();
        input_ = udev_ ? libinput_udev_create_context(&interface, this, udev_) : nullptr;
        if (!input_) {
            throw std::runtime_error("no libinput");
        }
        libinput_log_set_handler(input_, [](libinput*, libinput_log_priority, const char*, va_list) {});
    }

    int run();

  private:
    int open(const char* path, int flags);
    void accept_client();
    void drop_client();
    void read_client();
    void on_message(const fbi_message& message);
    void send(std::uint32_t type, int a = 0, int b = 0);
    bool allowed();
    bool locked(const char* session);
    void tick();
    void begin();
    void end(int reason);
    void give_back();
    bool held() const;
    void enable_pointers(bool on);
    void read_input();
    void on_event(libinput_event* event);
    void on_key(int code, bool down, bool ours);
    void return_key(int code, bool down);

    int listener_;
    std::string only_;
    bool refuse_{};
    udev* udev_{};
    libinput* input_{};
    bool assigned_{};
    std::map<int, Device> devices_; // open ones, by descriptor
    std::vector<libinput_device*> pointers_; // only pointers: closed while nothing captures

    int client_{-1};
    uid_t user_{};
    std::set<std::pair<int, int>> watched_;
    std::multiset<int> modifiers_; // codes held

    int wanted_{};   // what the program asked for
    int captured_{}; // what it gets now
    bool returning_{}; // the devices are still ours until the keys come up
    Clock::time_point return_by_{};
    Clock::time_point heard_{};
    Clock::time_point checked_{};
    std::set<int> down_; // keys and buttons the program knows as pressed
    int media_{-1};      // the keyboard for return_key
};

int Service::open(const char* path, int flags) {
    const int fd = ::open(path, flags | O_CLOEXEC);
    if (fd < 0) {
        return -errno;
    }
    unsigned char keys[KEY_MAX / 8 + 1]{}, relative[REL_MAX / 8 + 1]{}, absolute[ABS_MAX / 8 + 1]{},
        properties[INPUT_PROP_MAX / 8 + 1]{};
    char name[256]{};
    ::ioctl(fd, EVIOCGBIT(EV_KEY, sizeof keys), keys);
    ::ioctl(fd, EVIOCGBIT(EV_REL, sizeof relative), relative);
    ::ioctl(fd, EVIOCGBIT(EV_ABS, sizeof absolute), absolute);
    ::ioctl(fd, EVIOCGPROP(sizeof properties), properties);
    ::ioctl(fd, EVIOCGNAME(sizeof name - 1), name);
    Device device;
    device.path = path;
    device.keyboard = bit(keys, KEY_A) && bit(keys, KEY_Z);
    // A touch screen stays the desktop's.
    device.pointer = bit(keys, BTN_LEFT) && ((bit(relative, REL_X) && bit(relative, REL_Y)) ||
                                             (bit(absolute, ABS_X) && !bit(properties, INPUT_PROP_DIRECT)));
    const bool ours = std::strcmp(name, return_device_name) == 0;
    if (ours || !(device.keyboard || device.pointer) || (!only_.empty() && only_ != name)) {
        ::close(fd); // power button, lid and the like: none of our business
        return -ENODEV;
    }
    devices_[fd] = device;
    return fd;
}

void Service::send(std::uint32_t type, int a, int b) {
    if (client_ < 0) {
        return;
    }
    const fbi_message message{type, a, b, 0};
    if (::send(client_, &message, sizeof message, MSG_DONTWAIT | MSG_NOSIGNAL) != sizeof message) {
        ::shutdown(client_, SHUT_RDWR); // gone, or it doesn't read: read_client() sees the end
    }
}

void Service::accept_client() {
    const int fd = ::accept4(listener_, nullptr, nullptr, SOCK_CLOEXEC | SOCK_NONBLOCK);
    if (fd < 0) {
        return;
    }
    ucred peer{};
    socklen_t size = sizeof peer;
    if (::getsockopt(fd, SOL_SOCKET, SO_PEERCRED, &peer, &size) != 0) {
        ::close(fd);
        return;
    }
    if (client_ >= 0) {
        // One at a time, but another user's program, left running or not,
        // doesn't keep out that of the one at the computer.
        uid_t user{};
        if (peer.uid == user_ || sd_seat_get_active("seat0", nullptr, &user) < 0 || user != peer.uid) {
            ::close(fd);
            return;
        }
        drop_client();
    }
    client_ = fd;
    user_ = peer.uid;
    heard_ = Clock::now();
    send(FBI_HELLO, FBI_VERSION);
}

void Service::drop_client() {
    wanted_ = 0;
    watched_.clear();
    if (captured_) {
        end(FBI_ASKED);
    } else {
        enable_pointers(false);
    }
    ::close(client_);
    client_ = -1;
}

void Service::read_client() {
    // Not without end: a program that floods us mustn't keep us from tick().
    for (int i = 0; i < 64; ++i) {
        fbi_message message{};
        const auto size = ::recv(client_, &message, sizeof message, MSG_DONTWAIT);
        if (size < 0 && (errno == EAGAIN || errno == EINTR)) {
            return;
        }
        if (size != sizeof message) {
            drop_client();
            return;
        }
        heard_ = Clock::now();
        on_message(message);
    }
}

void Service::on_message(const fbi_message& message) {
    switch (message.type) {
    case FBI_WATCH:
        if (message.b == 0) {
            watched_.clear();
        } else if ((message.a & (FBI_CTRL | FBI_ALT | FBI_SUPER)) && !modifier(message.b) && watched_.size() < 8) {
            watched_.insert({message.a, message.b}); // plain keys and Shift are typing, not hotkeys
        }
        break;
    case FBI_CAPTURE: {
        const int what = message.a & (FBI_KEYBOARD | FBI_POINTER);
        if (what == wanted_) {
            break;
        }
        if (captured_) {
            end(FBI_ASKED); // a change of what is captured starts anew
        }
        wanted_ = what;
        if (what) {
            tick();
        } else {
            enable_pointers(false);
        }
        break;
    }
    case FBI_RETURN:
        if (captured_ && may_return(message.a)) {
            return_key(message.a, message.b != 0);
        }
        break;
    default:
        break; // FBI_ALIVE: heard_ is all
    }
}

// Whether the client's user is the one at the computer, with the screen open.
bool Service::allowed() {
    if (!only_.empty()) {
        return !refuse_;
    }
    char* session = nullptr;
    uid_t user{};
    if (sd_seat_get_active("seat0", &session, &user) < 0) {
        return false;
    }
    const bool good = user == user_ && !locked(session);
    std::free(session);
    return good;
}

// As the desktop's lock screen tells logind. Unknown counts as locked.
bool Service::locked(const char* session) {
    sd_bus* bus = nullptr;
    if (sd_bus_default_system(&bus) < 0) {
        return true;
    }
    sd_bus_set_method_call_timeout(bus, 300000);
    char* path = nullptr;
    int hint = 1;
    if (sd_bus_path_encode("/org/freedesktop/login1/session", session, &path) >= 0) {
        if (sd_bus_get_property_trivial(bus, "org.freedesktop.login1", path, "org.freedesktop.login1.Session",
                                        "LockedHint", nullptr, 'b', &hint) < 0) {
            hint = 1;
        }
        std::free(path);
    }
    sd_bus_unref(bus);
    return hint != 0;
}

// Pointers are of interest only while they are captured: closed, a mouse's
// thousand reports a second cost nothing.
void Service::enable_pointers(bool on) {
    for (auto* device : pointers_) {
        libinput_device_config_send_events_set_mode(device, on ? LIBINPUT_CONFIG_SEND_EVENTS_ENABLED
                                                               : LIBINPUT_CONFIG_SEND_EVENTS_DISABLED);
    }
}

// Whether a key, a button or a finger is down on a device that is or should
// be ours. Taken now, its release would be missing on the other side.
bool Service::held() const {
    for (const auto& [fd, device] : devices_) {
        if (!device.grabbed && !device.wanted(wanted_)) {
            continue;
        }
        unsigned char keys[KEY_MAX / 8 + 1]{};
        ::ioctl(fd, EVIOCGKEY(sizeof keys), keys);
        if (std::any_of(std::begin(keys), std::end(keys), [](unsigned char part) { return part != 0; })) {
            return true;
        }
    }
    return false;
}

void Service::begin() {
    bool any = false;
    for (auto& [fd, device] : devices_) {
        if (device.wanted(wanted_) && !device.grabbed) {
            device.grabbed = ::ioctl(fd, EVIOCGRAB, 1) == 0;
        } else if (device.grabbed && !device.wanted(wanted_)) {
            ::ioctl(fd, EVIOCGRAB, 0);
            device.grabbed = false;
        }
        any |= device.grabbed;
    }
    // Pressed since the last look, before the devices were ours: the desktop
    // saw that but wouldn't see the release. For it the key would stay down,
    // and its touchpad off as while typing. So they go back until it's up.
    if (any && held()) {
        const bool pointers = wanted_ & FBI_POINTER;
        give_back();
        enable_pointers(pointers);
        return; // tick() tries again
    }
    returning_ = false;
    read_input(); // what came before was the desktop's too
    if (!any) {
        wanted_ = 0;
        enable_pointers(false);
        send(FBI_CAPTURED, 0, FBI_NO_DEVICE);
        return;
    }
    down_.clear();
    captured_ = wanted_;
    send(FBI_CAPTURED, captured_, FBI_ASKED);
}

// The program gets nothing from here on; the devices go back once the keys
// are up, or soon after if they stay down.
void Service::end(int reason) {
    for (const int code : down_) {
        send(code >= BTN_MISC && code < KEY_OK ? FBI_BUTTON : FBI_KEY, code, 0);
    }
    down_.clear();
    captured_ = 0;
    wanted_ = 0;
    returning_ = true;
    return_by_ = Clock::now() + milliseconds(2000);
    send(FBI_CAPTURED, 0, reason);
}

void Service::give_back() {
    for (auto& [fd, device] : devices_) {
        if (device.grabbed) {
            ::ioctl(fd, EVIOCGRAB, 0);
            device.grabbed = false;
        }
    }
    returning_ = false;
    enable_pointers(false);
}

void Service::tick() {
    const auto now = Clock::now();
    if (captured_ && now - heard_ > milliseconds(FBI_SILENCE_MS)) {
        end(FBI_SILENT);
    }
    if (captured_ && now - checked_ > milliseconds(500)) {
        checked_ = now;
        if (!allowed()) {
            end(FBI_LOCKED);
        }
    }
    if (wanted_ && !captured_) {
        if (now - heard_ > milliseconds(FBI_SILENCE_MS)) {
            wanted_ = 0;
            enable_pointers(false);
        } else {
            enable_pointers(wanted_ & FBI_POINTER);
            if (!held()) {
                // Each time anew, right before: an answer from a moment ago
                // would let a refused program in when it asks again at once.
                checked_ = now;
                if (allowed()) {
                    begin();
                } else {
                    wanted_ = 0;
                    enable_pointers(false);
                    send(FBI_CAPTURED, 0, FBI_LOCKED);
                }
            }
        }
    }
    if (returning_ && !wanted_ && (now > return_by_ || !held())) {
        give_back();
    }
}

void Service::read_input() {
    libinput_dispatch(input_);
    while (auto* event = libinput_get_event(input_)) {
        on_event(event);
        libinput_event_destroy(event);
    }
}

void Service::on_key(int code, bool down, bool ours) {
    if (modifier(code)) {
        if (down) {
            modifiers_.insert(code);
        } else if (const auto one = modifiers_.find(code); one != modifiers_.end()) {
            modifiers_.erase(one);
        }
    }
    if (captured_) {
        if (ours && (down ? down_.insert(code).second : down_.erase(code) > 0)) {
            send(FBI_KEY, code, down);
        }
        return;
    }
    if (down && !watched_.empty()) {
        int held = 0;
        for (const int other : modifiers_) {
            held |= modifier(other);
        }
        if (held == FBI_ALT && modifiers_.contains(KEY_RIGHTALT)) {
            return; // AltGr: letters and signs in many languages, so it is typing
        }
        if (watched_.contains({held, code}) && allowed()) {
            send(FBI_HOTKEY, held, code);
        }
    }
}

void Service::on_event(libinput_event* event) {
    auto* device = libinput_event_get_device(event);
    const auto type = libinput_event_get_type(event);
    if (type == LIBINPUT_EVENT_DEVICE_ADDED) {
        if (libinput_device_config_tap_get_finger_count(device) > 0) {
            libinput_device_config_tap_set_enabled(device, LIBINPUT_CONFIG_TAP_ENABLED);
        }
        if (!libinput_device_has_capability(device, LIBINPUT_DEVICE_CAP_KEYBOARD)) {
            pointers_.push_back(libinput_device_ref(device));
            if (!(wanted_ & FBI_POINTER)) {
                libinput_device_config_send_events_set_mode(device, LIBINPUT_CONFIG_SEND_EVENTS_DISABLED);
            }
        }
        if (captured_) { // plugged in just now: nothing is held on it yet
            const auto path = std::string("/dev/input/") + libinput_device_get_sysname(device);
            for (auto& [fd, known] : devices_) {
                if (known.path == path && known.wanted(captured_) && !known.grabbed) {
                    known.grabbed = ::ioctl(fd, EVIOCGRAB, 1) == 0;
                }
            }
        }
        return;
    }
    if (type == LIBINPUT_EVENT_DEVICE_REMOVED) {
        if (const auto one = std::find(pointers_.begin(), pointers_.end(), device); one != pointers_.end()) {
            pointers_.erase(one);
            libinput_device_unref(device);
        }
        return;
    }
    const auto path = std::string("/dev/input/") + libinput_device_get_sysname(device);
    const bool ours = std::any_of(devices_.begin(), devices_.end(),
                                  [&path](const auto& known) { return known.second.path == path && known.second.grabbed; });
    if (type == LIBINPUT_EVENT_KEYBOARD_KEY) {
        auto* key = libinput_event_get_keyboard_event(event);
        const bool down = libinput_event_keyboard_get_key_state(key) == LIBINPUT_KEY_STATE_PRESSED;
        // The same key on two keyboards is one key.
        if (libinput_event_keyboard_get_seat_key_count(key) == (down ? 1u : 0u)) {
            on_key(static_cast<int>(libinput_event_keyboard_get_key(key)), down, ours && (captured_ & FBI_KEYBOARD));
        }
        return;
    }
    if (!ours || !(captured_ & FBI_POINTER)) {
        return;
    }
    auto* pointer = libinput_event_get_pointer_event(event);
    if (type == LIBINPUT_EVENT_POINTER_MOTION) {
        send(FBI_MOTION, static_cast<int>(std::lround(libinput_event_pointer_get_dx(pointer) * 256)),
             static_cast<int>(std::lround(libinput_event_pointer_get_dy(pointer) * 256)));
    } else if (type == LIBINPUT_EVENT_POINTER_BUTTON) {
        const auto code = static_cast<int>(libinput_event_pointer_get_button(pointer));
        const bool down = libinput_event_pointer_get_button_state(pointer) == LIBINPUT_BUTTON_STATE_PRESSED;
        if (libinput_event_pointer_get_seat_button_count(pointer) == (down ? 1u : 0u) &&
            (down ? down_.insert(code).second : down_.erase(code) > 0)) {
            send(FBI_BUTTON, code, down);
        }
    } else if (type == LIBINPUT_EVENT_POINTER_SCROLL_WHEEL || type == LIBINPUT_EVENT_POINTER_SCROLL_FINGER ||
               type == LIBINPUT_EVENT_POINTER_SCROLL_CONTINUOUS) {
        const auto along = [&](libinput_pointer_axis axis) {
            if (!libinput_event_pointer_has_axis(pointer, axis)) {
                return 0;
            }
            // Fingers give pixels, 15 of them are as far as a wheel's step.
            return static_cast<int>(std::lround(type == LIBINPUT_EVENT_POINTER_SCROLL_WHEEL
                                                    ? libinput_event_pointer_get_scroll_value_v120(pointer, axis)
                                                    : libinput_event_pointer_get_scroll_value(pointer, axis) * 8));
        };
        const int down = along(LIBINPUT_POINTER_AXIS_SCROLL_VERTICAL);
        const int right = along(LIBINPUT_POINTER_AXIS_SCROLL_HORIZONTAL);
        if (down || right) {
            send(FBI_WHEEL, -down, right);
        }
    }
}

// Types a volume key and the like for the desktop, on a keyboard of its own.
void Service::return_key(int code, bool down) {
    if (media_ < 0) {
        media_ = ::open("/dev/uinput", O_WRONLY | O_NONBLOCK | O_CLOEXEC); // through a group, see the udev rules
        if (media_ < 0) {
            return;
        }
        ::ioctl(media_, UI_SET_EVBIT, EV_KEY);
        for (int key = 0; key < KEY_MAX; ++key) {
            if (may_return(key)) {
                ::ioctl(media_, UI_SET_KEYBIT, key);
            }
        }
        uinput_setup setup{};
        setup.id.bustype = BUS_VIRTUAL;
        std::strncpy(setup.name, return_device_name, sizeof setup.name - 1);
        ::ioctl(media_, UI_DEV_SETUP, &setup);
        ::ioctl(media_, UI_DEV_CREATE);
        ::usleep(150000); // the desktop has to notice it
    }
    input_event events[2]{};
    events[0].type = EV_KEY;
    events[0].code = static_cast<unsigned short>(code);
    events[0].value = down;
    events[1].type = EV_SYN;
    if (::write(media_, events, sizeof events) < 0) {
        return;
    }
}

int Service::run() {
    auto alone_since = Clock::now();
    for (;;) {
        // Without a program connected no device is even open.
        if (client_ >= 0 && !assigned_) {
            if (libinput_udev_assign_seat(input_, "seat0") != 0) {
                return 1;
            }
            assigned_ = true;
        }
        pollfd waits[3]{{listener_, POLLIN, 0}, {client_, POLLIN, 0}, {libinput_get_fd(input_), POLLIN, 0}};
        const bool soon = returning_ || (wanted_ && !captured_);
        ::poll(waits, 3, soon ? 10 : 250);
        if (waits[0].revents) {
            accept_client();
        }
        if (assigned_) {
            read_input();
        }
        if (client_ >= 0 && waits[1].revents) {
            read_client();
        }
        tick();
        if (client_ >= 0) {
            alone_since = Clock::now();
        } else if (!returning_ && Clock::now() - alone_since > std::chrono::seconds(2)) {
            return 0; // systemd holds the socket and starts us again
        }
    }
}

} // namespace

int main(int argc, char** argv) {
    // --test <socket> <device> [refuse]: serves on a socket of its own, with
    // that device only, and refuses to capture it if told so. Needs the rights to it, so it gives nobody any.
    std::string only;
    int listener = -1;
    if (argc >= 4 && std::strcmp(argv[1], "--test") == 0) {
        only = argv[3];
        sockaddr_un address{};
        address.sun_family = AF_UNIX;
        std::strncpy(address.sun_path, argv[2], sizeof address.sun_path - 1);
        listener = ::socket(AF_UNIX, SOCK_SEQPACKET | SOCK_CLOEXEC | SOCK_NONBLOCK, 0);
        if (::bind(listener, reinterpret_cast<sockaddr*>(&address), sizeof address) != 0 || ::listen(listener, 4) != 0) {
            std::cerr << "framebridge-input: no socket\n";
            return 1;
        }
    } else if (argc == 1 && sd_listen_fds(1) == 1) {
        listener = SD_LISTEN_FDS_START;
    }
    if (listener >= 0) {
        ::fcntl(listener, F_SETFL, O_NONBLOCK);
    } else {
        std::cerr << "framebridge-input: systemd starts this, through framebridge-input.socket\n";
        return 64;
    }
    try {
        return Service(listener, only, argc == 5).run();
    } catch (const std::exception& error) {
        std::cerr << "framebridge-input: " << error.what() << '\n';
        return 1;
    }
}
