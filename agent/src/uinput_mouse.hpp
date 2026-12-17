#pragma once

#include "mouse_sink.hpp"

#include <filesystem>
#include <set>

namespace framebridge {

// A virtual kernel mouse, a device of its own beside the virtual keyboard so
// the compositor classifies each correctly. It moves the system pointer of
// whatever Gamescope or KWin shows (Desktop mode, a stream, a 2D app); VR
// overlays take laser pointers, not this. It exists only while this object
// lives and releases every button before it goes.
class UInputMouse : public MouseSink {
  public:
    UInputMouse();
    ~UInputMouse() override;
    UInputMouse(const UInputMouse&) = delete;
    UInputMouse& operator=(const UInputMouse&) = delete;
    void move(int dx, int dy) override;
    void wheel(int vertical, int horizontal) override;
    bool button(std::uint16_t code, bool down) override;
    void release_all() override;
    std::string name() const override { return "uinput"; }
    // /dev/input/eventN of this device, for the self-test; empty if unknown.
    std::filesystem::path event_node() const;

  private:
    void emit(int type, int code, int value);
    int fd_{-1};
    std::set<std::uint16_t> held_;
    // High-resolution wheel steps not yet a whole notch, for the classic
    // wheel events that applications without hi-res support read.
    int vertical_rest_{}, horizontal_rest_{};
};

} // namespace framebridge
