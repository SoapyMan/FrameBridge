#pragma once

#include <cstdint>
#include <set>
#include <string>

namespace framebridge {

// Where remote mouse input goes. Motion is relative, in the PC's pixels;
// wheel steps are in 1/120 of a notch; buttons are evdev codes (BTN_LEFT
// 0x110 ... BTN_TASK 0x117). A sink for a VR shell could turn the same calls
// into a laser or panel cursor instead of a system pointer. Every
// implementation releases its buttons in release_all() and its destructor.
class MouseSink {
  public:
    virtual ~MouseSink() = default;
    virtual void move(int dx, int dy) = 0;
    virtual void wheel(int vertical, int horizontal) = 0;
    virtual bool button(std::uint16_t code, bool down) = 0;
    virtual void release_all() = 0;
    // The PC's mouse has just been captured for this sink: one that shows
    // something where the wearer looks (the laser) shows it now.
    virtual void wake() {}
    virtual std::string name() const = 0;
};

inline constexpr std::uint16_t first_button = 0x110; // BTN_LEFT
inline constexpr std::uint16_t last_button = 0x117;  // BTN_TASK

class NullMouse : public MouseSink {
  public:
    void move(int, int) override { ++events_; }
    void wheel(int, int) override { ++events_; }
    bool button(std::uint16_t code, bool down) override {
        if (code < first_button || code > last_button) {
            return false;
        }
        down ? (void)held_.insert(code) : (void)held_.erase(code);
        ++events_;
        return true;
    }
    void release_all() override { held_.clear(); }
    std::string name() const override { return "none"; }

  private:
    std::set<std::uint16_t> held_;
    std::size_t events_{};
};

} // namespace framebridge
