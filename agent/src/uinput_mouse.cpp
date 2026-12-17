#include "uinput_mouse.hpp"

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

UInputMouse::UInputMouse() {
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
    check(::ioctl(fd_, UI_SET_EVBIT, EV_REL), "UI_SET_EVBIT");
    check(::ioctl(fd_, UI_SET_EVBIT, EV_SYN), "UI_SET_EVBIT");
    for (int code = first_button; code <= last_button; ++code) {
        check(::ioctl(fd_, UI_SET_KEYBIT, code), "UI_SET_KEYBIT");
    }
    for (const int axis : {REL_X, REL_Y, REL_WHEEL, REL_HWHEEL, REL_WHEEL_HI_RES, REL_HWHEEL_HI_RES}) {
        check(::ioctl(fd_, UI_SET_RELBIT, axis), "UI_SET_RELBIT");
    }
    check(::ioctl(fd_, UI_SET_PROPBIT, INPUT_PROP_POINTER), "UI_SET_PROPBIT");
    uinput_setup setup{};
    setup.id.bustype = BUS_VIRTUAL;
    setup.id.vendor = 0x1209; // pid.codes test range, as the keyboard
    setup.id.product = 0xf4e8;
    setup.id.version = 2;
    std::strncpy(setup.name, "FrameBridge Mouse", UINPUT_MAX_NAME_SIZE - 1);
    check(::ioctl(fd_, UI_DEV_SETUP, &setup), "UI_DEV_SETUP");
    check(::ioctl(fd_, UI_DEV_CREATE), "UI_DEV_CREATE");
}

UInputMouse::~UInputMouse() {
    if (fd_ >= 0) {
        release_all();
        ::ioctl(fd_, UI_DEV_DESTROY);
        ::close(fd_);
    }
}

std::filesystem::path UInputMouse::event_node() const { return uinput_event_node(fd_); }

void UInputMouse::emit(int type, int code, int value) {
    input_event event{};
    event.type = static_cast<unsigned short>(type);
    event.code = static_cast<unsigned short>(code);
    event.value = value;
    [[maybe_unused]] const auto written = ::write(fd_, &event, sizeof event);
}

void UInputMouse::move(int dx, int dy) {
    if (fd_ < 0 || (dx == 0 && dy == 0)) {
        return;
    }
    if (dx != 0) {
        emit(EV_REL, REL_X, dx);
    }
    if (dy != 0) {
        emit(EV_REL, REL_Y, dy);
    }
    emit(EV_SYN, SYN_REPORT, 0);
}

void UInputMouse::wheel(int vertical, int horizontal) {
    if (fd_ < 0 || (vertical == 0 && horizontal == 0)) {
        return;
    }
    // Hi-res steps for applications that read them, and a classic notch
    // each time 120 of them add up, as a real high-resolution wheel reports.
    if (vertical != 0) {
        emit(EV_REL, REL_WHEEL_HI_RES, vertical);
        vertical_rest_ += vertical;
        if (const int notches = vertical_rest_ / 120; notches != 0) {
            emit(EV_REL, REL_WHEEL, notches);
            vertical_rest_ -= notches * 120;
        }
    }
    if (horizontal != 0) {
        emit(EV_REL, REL_HWHEEL_HI_RES, horizontal);
        horizontal_rest_ += horizontal;
        if (const int notches = horizontal_rest_ / 120; notches != 0) {
            emit(EV_REL, REL_HWHEEL, notches);
            horizontal_rest_ -= notches * 120;
        }
    }
    emit(EV_SYN, SYN_REPORT, 0);
}

bool UInputMouse::button(std::uint16_t code, bool down) {
    if (fd_ < 0 || code < first_button || code > last_button) {
        return false;
    }
    if (down == held_.contains(code)) {
        return true;
    }
    emit(EV_KEY, code, down ? 1 : 0);
    emit(EV_SYN, SYN_REPORT, 0);
    down ? (void)held_.insert(code) : (void)held_.erase(code);
    return true;
}

void UInputMouse::release_all() {
    vertical_rest_ = horizontal_rest_ = 0;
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

} // namespace framebridge
