#pragma once

#include <cstdint>

namespace framebridge {

// When a headset lying awake is put to sleep. SteamOS has a setting for it,
// which does nothing on the Frame (seen on SteamOS with SteamVR 2.19.5).
// Times in seconds of a clock that stands still while the Frame sleeps.
class SleepRule {
  public:
    // `idle`: off the head, its screens off, on battery. True when it has
    // been so for `minutes`, 0 being never.
    bool due(bool idle, int minutes, double now);
    // Not now: something is going on, or it was asked to sleep and didn't.
    void postpone(double until) { not_before_ = until; }
    // It has been asleep: whoever woke it gets the whole time again.
    void restart() { idle_since_ = -1; }

  private:
    double idle_since_{-1}; // -1: in use or charging
    double not_before_{};
};

// Whether the Frame works for somebody with its screens off: a download or
// another stream of data, or an SSH connection in use besides FrameBridge's.
class FrameUse {
  public:
    // Compares with the call before; ask about once a minute.
    bool busy(double now);

  private:
    std::uint64_t bytes_{};
    double at_{-1};
};

// Seconds the Frame has spent asleep since it started.
double seconds_asleep();
// Asks logind, which lets SteamVR prepare. It grants this to the user's
// services, not to a session over SSH. False when it refused.
bool suspend_frame();

} // namespace framebridge
