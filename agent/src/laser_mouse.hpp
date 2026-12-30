#pragma once

#include "mouse_sink.hpp"

#include <functional>
#include <optional>
#include <set>
#include <string>

namespace framebridge {

// The PC's mouse as a SteamVR laser: FrameBridge's driver
// (driver/, $XDG_RUNTIME_DIR/framebridge-laser.sock) adds a controller whose
// ray SteamVR draws; motion turns the ray, the left, right and middle
// buttons click and the wheel scrolls in the dashboard and overlays; the
// side (back) button shows and hides the dashboard. The laser appears on
// the first motion or click, aimed where the head looks, and goes on release_all()
// (capture off, headset off, a silent PC) and with this object.
class LaserMouse : public MouseSink {
  public:
    // Whether the laser is now the dashboard's pointer; empty when unknown.
    using PointerCheck = std::function<std::optional<bool>()>;
    // Throws when the driver is not listening (not installed, SteamVR off).
    // `is_lost`: the dashboard is open, but no device has its pointer.
    explicit LaserMouse(PointerCheck is_pointer = {}, std::function<bool()> is_lost = {});
    ~LaserMouse() override;
    LaserMouse(const LaserMouse&) = delete;
    LaserMouse& operator=(const LaserMouse&) = delete;
    void move(int dx, int dy) override;
    void wheel(int vertical, int horizontal) override;
    bool button(std::uint16_t code, bool down) override;
    void release_all() override;
    void wake() override;
    std::string name() const override { return "laser"; }

    static std::string socket_path();
    // The serial the driver gives its controller.
    static constexpr const char* serial = "framebridge-laser";
    static bool available();

  private:
    bool command(const std::string& line);
    void show();
    void take_pointer();
    PointerCheck is_pointer_;
    std::function<bool()> is_lost_;
    int wheel_rest_{};
    double next_check_{}, next_tap_{}, next_nudge_{};
    double next_return_{};  // when a laser the helper didn't help is shown anew
    double hidden_until_{}; // not shown before that, so SteamVR sees it gone
    int refused_{}; // takes in a row that SteamVR didn't answer
    int last_seen_{-2}; // last pointer check, for the log
    int fd_{-1};
    bool shown_{};
    std::set<std::uint16_t> held_;
};

} // namespace framebridge
