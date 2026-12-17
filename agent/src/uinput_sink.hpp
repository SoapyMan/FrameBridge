#pragma once

#include "key_sink.hpp"

#include <filesystem>
#include <set>

namespace framebridge {

// A virtual kernel keyboard. The compositor (Gamescope, or KWin in Desktop
// mode) reads it like any USB keyboard and applies its own keymap, so
// characters follow the Frame's active layout. The device exists only while
// this object lives, and every key it pressed is released before it goes.
class UInputSink : public KeySink {
  public:
    UInputSink();
    ~UInputSink() override;
    UInputSink(const UInputSink&) = delete;
    UInputSink& operator=(const UInputSink&) = delete;
    bool key(std::uint16_t code, bool down) override;
    void release_all() override;
    std::string name() const override { return "uinput"; }
    // /dev/input/eventN of this device, for the self-test; empty if unknown.
    std::filesystem::path event_node() const;

  private:
    void emit(int type, int code, int value);
    int fd_{-1};
    std::set<std::uint16_t> held_;
};

// /dev/input/eventN of the uinput device behind `fd`; empty if unknown.
std::filesystem::path uinput_event_node(int fd);

// Highest evdev code the device declares and accepts.
inline constexpr std::uint16_t max_key_code = 248; // KEY_MICMUTE

} // namespace framebridge
