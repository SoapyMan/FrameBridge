#include "laser_mouse.hpp"

#include <cerrno>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <iostream>
#include <stdexcept>
#include <sys/socket.h>
#include <sys/un.h>
#include <unistd.h>

namespace framebridge {

namespace {

// PC pixels to degrees: a 1000-pixel sweep turns the ray by 40 degrees,
// close to the panel's width at its usual distance.
constexpr double degrees_per_pixel = 0.04;

int connect_to(const std::string& path) {
    sockaddr_un address{};
    address.sun_family = AF_UNIX;
    if (path.size() >= sizeof address.sun_path) {
        return -1;
    }
    std::memcpy(address.sun_path, path.c_str(), path.size() + 1);
    const int fd = ::socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
    if (fd < 0) {
        return -1;
    }
    if (::connect(fd, reinterpret_cast<sockaddr*>(&address), sizeof address) != 0) {
        ::close(fd);
        return -1;
    }
    return fd;
}

double seconds_now() {
    return std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
}

} // namespace

std::string LaserMouse::socket_path() {
    const char* runtime = std::getenv("XDG_RUNTIME_DIR");
    std::string folder = runtime && *runtime ? runtime : "/run/user/" + std::to_string(::getuid());
    return folder + "/framebridge-laser.sock";
}

bool LaserMouse::available() {
    const int fd = connect_to(socket_path());
    if (fd < 0) {
        return false;
    }
    ::close(fd);
    return true;
}

LaserMouse::LaserMouse(PointerCheck is_pointer, std::function<bool()> is_lost)
    : is_pointer_(std::move(is_pointer)), is_lost_(std::move(is_lost)) {
    fd_ = connect_to(socket_path());
    if (fd_ < 0) {
        throw std::runtime_error("no laser driver at " + socket_path() + ": " + std::strerror(errno));
    }
}

LaserMouse::~LaserMouse() {
    release_all();
    if (fd_ >= 0) {
        ::close(fd_);
    }
}

// Commands are short lines; the driver reads them every SteamVR frame. A
// driver that stopped reading drops motion rather than stalling input.
// A restarted SteamVR has a new socket: one reconnect, then the line is lost.
bool LaserMouse::command(const std::string& line) {
    const std::string data = line + '\n';
    for (int attempt = 0; attempt < 2; ++attempt) {
        if (fd_ >= 0 && ::send(fd_, data.data(), data.size(), MSG_NOSIGNAL | MSG_DONTWAIT) ==
                            static_cast<ssize_t>(data.size())) {
            return true;
        }
        if (fd_ >= 0 && (errno == EAGAIN || errno == EWOULDBLOCK)) {
            return false;
        }
        if (fd_ >= 0) {
            ::close(fd_);
        }
        fd_ = connect_to(socket_path());
        shown_ = false; // a new driver starts hidden
    }
    return false;
}

void LaserMouse::show() {
    if (!shown_ && seconds_now() >= hidden_until_) {
        shown_ = command("show 1") && command("center");
        // SteamVR sees the controller connected a few frames later.
        next_check_ = seconds_now() + 0.2;
    }
}

// Shown, or brought back, where the wearer looks: at capture and at a
// switch to the laser, before any motion.
void LaserMouse::wake() {
    show();
    command("center");
}

void LaserMouse::move(int dx, int dy) {
    show();
    char line[64];
    // Right on the PC turns the ray right (negative yaw); down turns it down.
    std::snprintf(line, sizeof line, "move %.3f %.3f", -dx * degrees_per_pixel, -dy * degrees_per_pixel);
    command(line);
    take_pointer();
}

// SteamVR's dashboard keeps its pointer on the controller that had it until
// another one asks for it. The laser asks with "take", a button bound only
// to switchlaserhand, so it never clicks: at most once a second while shown
// and not the pointer, and before a left-button press. With no answer from
// SteamVR it never asks. A dashboard that closed during a drag leaves
// SteamVR deaf to that: then the driver connects a helper hand for a moment.
// Where that didn't help either, the laser goes for a moment and the helper
// comes again, as when the wearer captures anew.
void LaserMouse::take_pointer() {
    if (!is_pointer_ || !shown_ || !held_.empty()) {
        return;
    }
    const double now = seconds_now();
    if (now < next_check_) {
        return;
    }
    next_check_ = now + 0.25;
    const auto pointer = is_pointer_();
    const int seen = pointer ? (*pointer ? 1 : 0) : -1;
    if (seen != last_seen_) {
        last_seen_ = seen;
        std::cerr << "framebridge-agent: laser pointer " << (seen == 1 ? "ours" : seen == 0 ? "elsewhere" : "unknown")
                  << '\n';
    }
    if (pointer == false && now >= next_tap_) {
        std::cerr << "framebridge-agent: laser takes the pointer\n";
        next_tap_ = now + 1; // SteamVR answers the next check before it has switched
        command("take");
        if (refused_++ > 0 && is_lost_ && is_lost_()) {
            if (now >= next_nudge_) {
                std::cerr << "framebridge-agent: the pointer is lost, a helper frees it\n";
                next_nudge_ = now + 5;
                next_return_ = now + 1.5;
                command("nudge");
            } else if (now >= next_return_) {
                std::cerr << "framebridge-agent: the pointer is still lost, the laser comes anew\n";
                next_nudge_ = 0; // the helper again, at the next take
                command("show 0");
                shown_ = false;
                hidden_until_ = now + 0.3; // SteamVR has to see it gone
            }
        }
    } else if (pointer != false) {
        refused_ = 0; // ours, or the dashboard is closed
    }
}

// Whole notches go to the driver; the rest of a high-resolution step waits.
void LaserMouse::wheel(int vertical, int) {
    if (!shown_) {
        return;
    }
    wheel_rest_ += vertical;
    const int notches = wheel_rest_ / 120;
    if (notches != 0) {
        wheel_rest_ -= notches * 120;
        command("scroll " + std::to_string(notches));
    }
}

bool LaserMouse::button(std::uint16_t code, bool down) {
    if (code < first_button || code > last_button) {
        return false;
    }
    if (code == first_button && down && held_.empty()) {
        // A press while a real controller holds the pointer would only win
        // it back: take it first, so this press clicks or drags at once.
        const bool was_shown = shown_;
        show();
        if (was_shown) {
            next_check_ = 0;
        }
        take_pointer();
    }
    down ? (void)held_.insert(code) : (void)held_.erase(code);
    const char* name = code == first_button       ? "trigger" // BTN_LEFT
                       : code == first_button + 1 ? "right"   // BTN_RIGHT
                       : code == first_button + 2 ? "middle"  // BTN_MIDDLE
                       : code == first_button + 3 ? "system"  // BTN_SIDE: the dashboard
                                                  : nullptr;
    if (code == first_button + 3 && down) {
        show(); // a hidden dashboard draws no laser: this is the way back to it
    }
    if (name) {
        command(std::string(name) + (down ? " 1" : " 0"));
    }
    return true;
}

void LaserMouse::release_all() {
    held_.clear();
    wheel_rest_ = 0;
    command("trigger 0");
    command("right 0");
    command("middle 0");
    command("system 0");
    if (shown_) {
        command("show 0");
        shown_ = false;
    }
}

} // namespace framebridge
