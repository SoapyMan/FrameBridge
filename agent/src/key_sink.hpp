#pragma once

#include <cstdint>
#include <set>
#include <string>

namespace framebridge {

// Where remote keys go. Codes are Linux evdev key codes (KEY_*), never
// Windows scan codes or a keyboard's logical key IDs. Every implementation
// must release what it holds in release_all() and in its destructor.
class KeySink {
  public:
    virtual ~KeySink() = default;
    // False when the code is out of range or the device is gone.
    virtual bool key(std::uint16_t code, bool down) = 0;
    virtual void release_all() = 0;
    // Short, for status lines: "uinput", "none".
    virtual std::string name() const = 0;
};

// Accepts and forgets everything: for protocol tests that must not type.
class NullSink : public KeySink {
  public:
    bool key(std::uint16_t code, bool down) override {
        if (down) {
            held_.insert(code);
        } else {
            held_.erase(code);
        }
        ++events_;
        return true;
    }
    void release_all() override { held_.clear(); }
    std::string name() const override { return "none"; }
    std::size_t held() const { return held_.size(); }
    std::size_t events() const { return events_; }

  private:
    std::set<std::uint16_t> held_;
    std::size_t events_{};
};

} // namespace framebridge
