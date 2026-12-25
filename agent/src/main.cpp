// framebridge-agent: receives physical keys and clipboard text from a PC over
// its standard input and output (normally an ssh session started by the PC
// helper) and gives the keys to a virtual keyboard on the Frame. Writes only
// protocol frames to stdout; everything else goes to stderr, and neither ever
// carries typed keys or clipboard contents.
#include "battery_watch.hpp"
#include "session.hpp"
#include "driver_input.hpp"
#include "laser_mouse.hpp"
#include "uinput_mouse.hpp"
#include "uinput_sink.hpp"
#include "version.hpp"
#include "vr_keyboard.hpp"
#include "frame_clipboard.hpp"

#include <cerrno>
#include <cstdlib>
#include <chrono>
#include <csignal>
#include <cstring>
#include <fcntl.h>
#include <iostream>
#include <linux/input.h>
#include <memory>
#include <string>
#include <sys/ioctl.h>
#include <thread>
#include <unistd.h>

namespace {

void usage() {
    std::cerr << "usage: framebridge-agent [--stdio] [--keys auto|uinput|none] [--mouse auto|laser|uinput|none] [--no-clipboard] [--no-vr-keyboard]\n"
                 "       framebridge-agent --watch-vr-keyboard [seconds]\n"
                 "       framebridge-agent --watch-battery\n"
                 "       framebridge-agent --self-test\n"
                 "       framebridge-agent --version\n";
}

// Grabs a virtual device's own event node exclusively, so no application
// or compositor gets what it emits, runs `act`, and waits until `seen` has
// accepted every event it needs. Types and clicks nothing anywhere.
template <typename Device, typename Act, typename Seen>
bool grabbed_check(const char* what, Device& device, Act act, Seen seen) {
    std::filesystem::path node;
    int fd = -1;
    for (int attempt = 0; attempt < 50 && fd < 0; ++attempt) {
        node = device.event_node();
        if (!node.empty()) {
            fd = ::open(node.c_str(), O_RDONLY | O_NONBLOCK | O_CLOEXEC);
        }
        if (fd < 0) {
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        }
    }
    if (fd < 0) {
        std::cerr << "self-test: " << what << ": cannot open " << node << ": " << std::strerror(errno)
                  << '\n';
        return false;
    }
    if (::ioctl(fd, EVIOCGRAB, 1) < 0) {
        std::cerr << "self-test: " << what << ": cannot grab " << node << ": " << std::strerror(errno)
                  << '\n';
        ::close(fd);
        return false;
    }
    act();
    bool done = false;
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(1);
    while (!done && std::chrono::steady_clock::now() < deadline) {
        input_event event{};
        if (::read(fd, &event, sizeof event) == sizeof event) {
            done = seen(event);
        } else {
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
    }
    ::ioctl(fd, EVIOCGRAB, 0);
    ::close(fd);
    std::cerr << "self-test: " << what << " " << node << (done ? " OK\n" : " FAILED\n");
    return done;
}

int self_test() {
    framebridge::UInputSink keyboard;
    bool down = false, up = false;
    const bool keys = grabbed_check(
        "keyboard", keyboard,
        [&] {
            keyboard.key(KEY_A, true);
            keyboard.key(KEY_A, false);
        },
        [&](const input_event& event) {
            if (event.type == EV_KEY && event.code == KEY_A) {
                (event.value == 1 ? down : up) |= event.value <= 1;
            }
            return down && up;
        });
    framebridge::UInputMouse mouse;
    bool moved = false, clicked = false, released = false, scrolled = false;
    const bool pointer = grabbed_check(
        "mouse", mouse,
        [&] {
            mouse.move(3, -2);
            mouse.button(BTN_LEFT, true);
            mouse.button(BTN_LEFT, false);
            mouse.wheel(120, 0);
        },
        [&](const input_event& event) {
            moved |= event.type == EV_REL && event.code == REL_X && event.value == 3;
            clicked |= event.type == EV_KEY && event.code == BTN_LEFT && event.value == 1;
            released |= event.type == EV_KEY && event.code == BTN_LEFT && event.value == 0;
            scrolled |= event.type == EV_REL && event.code == REL_WHEEL && event.value == 1;
            return moved && clicked && released && scrolled;
        });
    return keys && pointer ? 0 : 1;
}

// Prints when SteamVR's keyboard opens and closes, and for which overlay,
// for a while: a check that this SteamVR sends the global events at all.
int watch_vr_keyboard(double seconds) {
    framebridge::VrKeyboard keyboard;
    int activity = -1;
    std::string pointer_text;
    const auto start = std::chrono::steady_clock::now();
    for (;;) {
        const double now =
            std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
        if (now > seconds) {
            return 0;
        }
        if (const auto change = keyboard.poll(now)) {
            std::cout << now << " s: " << (change->open ? "open for '" + change->overlay + "'" : "closed")
                      << std::endl;
        }
        if (auto pointer = keyboard.describe_pointer(); pointer != pointer_text) {
            pointer_text = pointer;
            std::cout << now << " s: " << pointer << std::endl;
        }
        if (keyboard.activity() != activity) {
            activity = keyboard.activity();
            std::cout << now << " s: headset activity " << activity << std::endl;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
    }
}

} // namespace

int main(int argc, char** argv) {
    std::signal(SIGPIPE, SIG_IGN); // a closed ssh shows as a failed write instead
    std::string keys = "auto";
    std::string mouse = "auto";
    bool clipboard = true;
    bool vr_keyboard = true;
    for (int i = 1; i < argc; ++i) {
        const std::string argument = argv[i];
        if (argument == "--stdio") {
            continue;
        } else if (argument == "--keys" && i + 1 < argc) {
            keys = argv[++i];
        } else if (argument == "--mouse" && i + 1 < argc) {
            mouse = argv[++i];
        } else if (argument == "--no-clipboard") {
            clipboard = false;
        } else if (argument == "--no-vr-keyboard") {
            vr_keyboard = false;
        } else if (argument == "--watch-vr-keyboard") {
            const double seconds = i + 1 < argc ? std::atof(argv[++i]) : 60;
            return watch_vr_keyboard(seconds > 0 ? seconds : 60);
        } else if (argument == "--watch-battery") {
            return framebridge::watch_battery();
        } else if (argument == "--self-test") {
            try {
                return self_test();
            } catch (const std::exception& error) {
                std::cerr << "self-test: " << error.what() << '\n';
                return 1;
            }
        } else if (argument == "--version") {
            std::cout << "framebridge-agent " << framebridge::agent_version << '\n';
            return 0;
        } else {
            usage();
            return 64;
        }
    }
    try {
        // The driver's devices while SteamVR runs with FrameBridge's driver:
        // vrcompositor reads only devices that existed when it started.
        const std::string driver_devices = framebridge::DriverLink::devices();
        const bool driver_keyboard = driver_devices.find("keyboard") != std::string::npos;
        std::unique_ptr<framebridge::KeySink> sink;
        if (keys == "auto" && driver_keyboard) {
            sink = std::make_unique<framebridge::DriverKeys>();
        } else if (keys == "uinput" || keys == "auto") {
            sink = std::make_unique<framebridge::UInputSink>();
        } else if (keys == "none") {
            sink = std::make_unique<framebridge::NullSink>();
        } else {
            usage();
            return 64;
        }
        std::unique_ptr<framebridge::VrKeyboard> watch;
        if (vr_keyboard) {
            watch = std::make_unique<framebridge::VrKeyboard>();
        }
        // Lives as long as the session that calls it, like `watch`.
        auto* vr = watch.get();
        auto make_laser = [vr] {
            framebridge::LaserMouse::PointerCheck check;
            std::function<bool()> lost;
            if (vr) {
                check = [vr] { return vr->is_dashboard_pointer(framebridge::LaserMouse::serial); };
                lost = [vr] { return vr->is_pointer_lost(); };
            }
            return std::make_unique<framebridge::LaserMouse>(std::move(check), std::move(lost));
        };
        framebridge::Session::MouseFactory pointer;
        if (mouse == "auto") {
            // The laser while the PC wants it and FrameBridge's SteamVR
            // driver listens, decided anew whenever the session makes its
            // mouse; else the system pointer.
            pointer = [make_laser](bool laser) -> std::unique_ptr<framebridge::MouseSink> {
                if (laser && framebridge::LaserMouse::available()) {
                    return make_laser();
                }
                if (framebridge::DriverLink::devices().find("mouse") != std::string::npos) {
                    return std::make_unique<framebridge::DriverPointer>();
                }
                return std::make_unique<framebridge::UInputMouse>();
            };
        } else if (mouse == "laser") {
            pointer = [make_laser](bool) { return make_laser(); };
        } else if (mouse == "uinput") {
            pointer = [](bool) { return std::make_unique<framebridge::UInputMouse>(); };
        } else if (mouse == "none") {
            pointer = [](bool) { return std::make_unique<framebridge::NullMouse>(); };
        } else {
            usage();
            return 64;
        }
        std::unique_ptr<framebridge::Clipboard> board;
        if (clipboard) {
            board = std::make_unique<framebridge::FrameClipboard>();
        }
        framebridge::Session session(STDIN_FILENO, STDOUT_FILENO, *sink, board.get(), std::move(pointer),
                                  watch.get());
        return session.run();
    } catch (const std::exception& error) {
        std::cerr << "framebridge-agent: " << error.what() << '\n';
        return 1;
    }
}
