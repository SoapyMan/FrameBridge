#include "uinput_sink.hpp"

#include <cerrno>
#include <cstring>
#include <fcntl.h>
#include <linux/uinput.h>
#include <stdexcept>
#include <string>
#include <sys/ioctl.h>
#include <unistd.h>

namespace framebridge {

UInputSink::UInputSink() {
    fd_ = ::open("/dev/uinput", O_WRONLY | O_NONBLOCK | O_CLOEXEC);
    if (fd_ < 0) {
        throw std::runtime_error(std::string("cannot open /dev/uinput: ") + std::strerror(errno));
    }
    auto check = [&](int result, const char* what) {
        if (result < 0) {
            const int error = errno;
            ::close(fd_);
            fd_ = -1;
            throw std::runtime_error(std::string(what) + ": " + std::strerror(error));
        }
    };
    check(::ioctl(fd_, UI_SET_EVBIT, EV_KEY), "UI_SET_EVBIT");
    check(::ioctl(fd_, UI_SET_EVBIT, EV_SYN), "UI_SET_EVBIT");
    // No EV_REP: the compositor repeats held keys itself, as it does for a
    // USB keyboard, and the PC never sends its own repeats.
    for (int code = 1; code <= max_key_code; ++code) {
        check(::ioctl(fd_, UI_SET_KEYBIT, code), "UI_SET_KEYBIT");
    }
    uinput_setup setup{};
    setup.id.bustype = BUS_VIRTUAL;
    setup.id.vendor = 0x1209; // pid.codes test range
    setup.id.product = 0xf4e7;
    setup.id.version = 2;
    std::strncpy(setup.name, "FrameBridge Keyboard", UINPUT_MAX_NAME_SIZE - 1);
    check(::ioctl(fd_, UI_DEV_SETUP, &setup), "UI_DEV_SETUP");
    check(::ioctl(fd_, UI_DEV_CREATE), "UI_DEV_CREATE");
}

UInputSink::~UInputSink() {
    if (fd_ >= 0) {
        release_all();
        ::ioctl(fd_, UI_DEV_DESTROY);
        ::close(fd_);
    }
}

void UInputSink::emit(int type, int code, int value) {
    input_event event{};
    event.type = static_cast<unsigned short>(type);
    event.code = static_cast<unsigned short>(code);
    event.value = value;
    // A full kernel queue drops the event; nothing better can be done here.
    [[maybe_unused]] const auto written = ::write(fd_, &event, sizeof event);
}

bool UInputSink::key(std::uint16_t code, bool down) {
    if (fd_ < 0 || code == 0 || code > max_key_code) {
        return false;
    }
    if (down == held_.contains(code)) {
        return true; // a duplicate down or a stray up changes nothing
    }
    emit(EV_KEY, code, down ? 1 : 0);
    emit(EV_SYN, SYN_REPORT, 0);
    if (down) {
        held_.insert(code);
    } else {
        held_.erase(code);
    }
    return true;
}

void UInputSink::release_all() {
    if (fd_ < 0 || held_.empty()) {
        held_.clear();
        return;
    }
    for (const auto code : held_) {
        emit(EV_KEY, code, 0);
    }
    emit(EV_SYN, SYN_REPORT, 0);
    held_.clear();
}

std::filesystem::path UInputSink::event_node() const { return uinput_event_node(fd_); }

std::filesystem::path uinput_event_node(int fd) {
    char name[64]{};
    if (fd < 0 || ::ioctl(fd, UI_GET_SYSNAME(sizeof name), name) < 0) {
        return {};
    }
    const std::filesystem::path device = std::filesystem::path("/sys/devices/virtual/input") / name;
    std::error_code error;
    for (const auto& entry : std::filesystem::directory_iterator(device, error)) {
        const auto file = entry.path().filename().string();
        if (file.starts_with("event")) {
            return std::filesystem::path("/dev/input") / file;
        }
    }
    return {};
}

} // namespace framebridge
