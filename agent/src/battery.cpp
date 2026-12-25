#include "battery.hpp"

#include <algorithm>
#include <cstdlib>
#include <filesystem>
#include <fstream>

namespace framebridge {
namespace {

std::string read_line(const std::filesystem::path& path) {
    std::ifstream file(path);
    std::string line;
    std::getline(file, line);
    return line;
}

} // namespace

std::optional<Battery> read_battery(const std::string& folder) {
    std::optional<Battery> battery;
    bool plugged = false;
    std::error_code error;
    for (std::filesystem::directory_iterator at(folder, error), end; !error && at != end; at.increment(error)) {
        const auto& supply = at->path();
        if (read_line(supply / "type") != "Battery") {
            // Chargers call themselves USB, Mains or, on the Frame, Unknown.
            plugged |= read_line(supply / "online") == "1";
            continue;
        }
        // A gamepad's or a headphone's battery has the scope Device.
        const auto capacity = read_line(supply / "capacity");
        if (battery || capacity.empty() || read_line(supply / "scope") == "Device") {
            continue;
        }
        battery.emplace();
        battery->percent = std::clamp(std::atoi(capacity.c_str()), 0, 100);
        const auto status = read_line(supply / "status");
        battery->state = status == "Charging" ? Battery::State::Charging
                         : status == "Full"   ? Battery::State::Full
                                              : Battery::State::Discharging;
    }
    if (battery) {
        battery->plugged = plugged;
    }
    return battery;
}

} // namespace framebridge
