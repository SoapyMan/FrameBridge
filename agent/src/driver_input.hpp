#pragma once

#include "key_sink.hpp"
#include "mouse_sink.hpp"

#include <set>
#include <string>

namespace framebridge {

// A connection to FrameBridge's SteamVR driver ($XDG_RUNTIME_DIR/framebridge-laser.sock),
// which owns the virtual keyboard and mouse while SteamVR runs: made before
// vrcompositor starts, so it reads them, and kept across agent reconnects.
// Sends block for at most a moment; a restarted driver is reconnected once
// per line (it released what the old connection held).
class DriverLink {
  public:
    DriverLink();
    ~DriverLink();
    DriverLink(const DriverLink&) = delete;
    DriverLink& operator=(const DriverLink&) = delete;
    bool send(const std::string& line);
    // The devices the driver has ("keyboard", "mouse"); empty without a driver.
    static std::string devices();

  private:
    int fd_{-1};
};

// Keys through the driver's keyboard.
class DriverKeys : public KeySink {
  public:
    bool key(std::uint16_t code, bool down) override;
    void release_all() override;
    std::string name() const override { return "driver"; }

  private:
    DriverLink link_;
    std::set<std::uint16_t> held_;
};

// The system pointer through the driver's mouse.
class DriverPointer : public MouseSink {
  public:
    ~DriverPointer() override { release_all(); }
    void move(int dx, int dy) override;
    void wheel(int vertical, int horizontal) override;
    bool button(std::uint16_t code, bool down) override;
    void release_all() override;
    std::string name() const override { return "driver"; }

  private:
    DriverLink link_;
    std::set<std::uint16_t> held_;
};

} // namespace framebridge
