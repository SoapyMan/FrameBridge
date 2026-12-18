#include "driver_input.hpp"

#include "laser_mouse.hpp"
#include "uinput_sink.hpp"

#include <cstring>
#include <poll.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <sys/un.h>
#include <unistd.h>

namespace framebridge {

namespace {

int connect_driver() {
    const std::string path = LaserMouse::socket_path();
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
    timeval limit{0, 200000}; // a stuck driver costs a key, not the session
    ::setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &limit, sizeof limit);
    if (::connect(fd, reinterpret_cast<sockaddr*>(&address), sizeof address) != 0) {
        ::close(fd);
        return -1;
    }
    return fd;
}

} // namespace

DriverLink::DriverLink() : fd_(connect_driver()) {}

DriverLink::~DriverLink() {
    if (fd_ >= 0) {
        ::close(fd_);
    }
}

bool DriverLink::send(const std::string& line) {
    const std::string data = line + '\n';
    for (int attempt = 0; attempt < 2; ++attempt) {
        if (fd_ >= 0 &&
            ::send(fd_, data.data(), data.size(), MSG_NOSIGNAL) == static_cast<ssize_t>(data.size())) {
            return true;
        }
        if (fd_ >= 0) {
            ::close(fd_);
        }
        fd_ = connect_driver();
    }
    return false;
}

std::string DriverLink::devices() {
    const int fd = connect_driver();
    if (fd < 0) {
        return "";
    }
    std::string reply;
    if (::send(fd, "hello\n", 6, MSG_NOSIGNAL) == 6) {
        pollfd ready{fd, POLLIN, 0};
        char data[128];
        while (reply.find('\n') == std::string::npos && ::poll(&ready, 1, 500) > 0) {
            const auto got = ::recv(fd, data, sizeof data, 0);
            if (got <= 0) {
                break;
            }
            reply.append(data, static_cast<std::size_t>(got));
        }
    }
    ::close(fd);
    const std::string prefix = "framebridge-driver 1";
    if (reply.rfind(prefix, 0) != 0) {
        return "";
    }
    return reply.substr(prefix.size(), reply.find('\n') - prefix.size());
}

bool DriverKeys::key(std::uint16_t code, bool down) {
    if (code == 0 || code > max_key_code) {
        return false;
    }
    if (down == held_.contains(code)) {
        return true;
    }
    down ? (void)held_.insert(code) : (void)held_.erase(code);
    return link_.send("key " + std::to_string(code) + (down ? " 1" : " 0"));
}

void DriverKeys::release_all() {
    for (const auto code : held_) {
        link_.send("key " + std::to_string(code) + " 0");
    }
    held_.clear();
}

void DriverPointer::move(int dx, int dy) {
    if (dx != 0 || dy != 0) {
        link_.send("mmove " + std::to_string(dx) + ' ' + std::to_string(dy));
    }
}

void DriverPointer::wheel(int vertical, int horizontal) {
    if (vertical != 0 || horizontal != 0) {
        link_.send("mwheel " + std::to_string(vertical) + ' ' + std::to_string(horizontal));
    }
}

bool DriverPointer::button(std::uint16_t code, bool down) {
    if (code < first_button || code > last_button) {
        return false;
    }
    if (down == held_.contains(code)) {
        return true;
    }
    down ? (void)held_.insert(code) : (void)held_.erase(code);
    link_.send("mbutton " + std::to_string(code) + (down ? " 1" : " 0"));
    return true;
}

void DriverPointer::release_all() {
    for (const auto code : held_) {
        link_.send("mbutton " + std::to_string(code) + " 0");
    }
    held_.clear();
}

} // namespace framebridge
