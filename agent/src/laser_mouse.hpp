#pragma once

#include "mouse_sink.hpp"

#include <functional>
#include <optional>
#include <set>
#include <string>

namespace framebridge {

// The PC's mouse as a SteamVR laser: FrameBridge's driver
// (driver/, $XDG_RUNTIME_DIR/framebridge-laser.sock) adds a controller whose
// ray SteamVR draws; motion turns the ray, the left button is its trigger,
// the dashboard and overlays take it as their click. The laser appears on
// the first motion or click, aimed where the head looks, and goes on release_all()
// (capture off, headset off, a silent PC) and with this object.
class LaserMouse : public MouseSink {
  public:
    // Whether the laser is now the dashboard's pointer; empty when unknown.
    using PointerCheck = std::function<std::optional<bool>()>;
    // The hand holding the pointer now: "left", "right" or "".
    using PointerHand = std::function<std::string()>;
    // Throws when the driver is not listening (not installed, SteamVR off).
    explicit LaserMouse(PointerCheck is_pointer = {}, PointerHand pointer_hand = {});
    ~LaserMouse() override;
    LaserMouse(const LaserMouse&) = delete;
    LaserMouse& operator=(const LaserMouse&) = delete;
    void move(int dx, int dy) override;
    void wheel(int vertical, int horizontal) override;
    bool button(std::uint16_t code, bool down) override;
    void release_all() override;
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
    PointerHand pointer_hand_;
    double next_check_{}, next_tap_{};
    int last_seen_{-2}; // last pointer check, for the log
    int fd_{-1};
    bool shown_{};
    std::set<std::uint16_t> held_;
};

} // namespace framebridge
