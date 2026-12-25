#pragma once

#include <optional>
#include <string>

namespace framebridge {

struct Battery {
    enum class State { Discharging = 0, Charging = 1, Full = 2 };
    int percent{};
    State state{State::Discharging};
    bool plugged{}; // external power is there, whether or not it is enough

    bool operator==(const Battery&) const = default;
};

// The Frame's own battery as the kernel reports it (no SteamVR, no root).
// Empty where there is none. `folder` is another one only in tests.
std::optional<Battery> read_battery(const std::string& folder = "/sys/class/power_supply");

} // namespace framebridge
