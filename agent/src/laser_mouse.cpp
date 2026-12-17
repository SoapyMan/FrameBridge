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

LaserMouse::LaserMouse(PointerCheck is_pointer, PointerHand pointer_hand)
    : is_pointer_(std::move(is_pointer)), pointer_hand_(std::move(pointer_hand)) {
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
    if (!shown_) {
        // The other hand than the pointer's: SteamVR moves the pointer to a
        // hand whose trigger is pressed only when that is not the hand
        // holding it (for that one a press is a click).
        const std::string held = pointer_hand_ ? pointer_hand_() : "";
        command(held == "right" ? "hand left" : "hand right");
        shown_ = command("show 1") && command("center");
        // SteamVR gives the hand over a few frames later: a press before
        // that would go to a hand-less controller.
        next_check_ = seconds_now() + 0.2;
    }
}

void LaserMouse::move(int dx, int dy) {
    show();
    char line[64];
    // Right on the PC turns the ray right (negative yaw); down turns it down.
    std::snprintf(line, sizeof line, "move %.3f %.3f", -dx * degrees_per_pixel, -dy * degrees_per_pixel);
    command(line);
    take_pointer();
}

// The laser takes the right hand when shown, but SteamVR's dashboard keeps
// its pointer on the hand that had it until a trigger on another hand is
// pressed: that press only moves the pointer, it clicks nothing. So while
// shown and not the pointer, the laser presses its trigger at most once a
// second, and before a left-button press;
// with no answer from SteamVR it never does.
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
        command("trigger 1");
        command("trigger 0");
    }
}

void LaserMouse::wheel(int, int) {} // no scrolling through the laser yet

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
    if (code == first_button) { // BTN_LEFT: the trigger
        command(down ? "trigger 1" : "trigger 0");
    }
    return true;
}

void LaserMouse::release_all() {
    held_.clear();
    command("trigger 0");
    if (shown_) {
        command("show 0");
        shown_ = false;
    }
}

} // namespace framebridge
