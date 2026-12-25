#include "battery.hpp"

#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iostream>

using framebridge::Battery;
using framebridge::read_battery;

static int failures;
#define CHECK(condition)                                                                           \
    do {                                                                                           \
        if (!(condition)) {                                                                        \
            std::cerr << __FILE__ << ":" << __LINE__ << ": " << #condition << '\n';                \
            ++failures;                                                                            \
        }                                                                                          \
    } while (0)

int main() {
    char name[] = "/tmp/framebridge-battery-XXXXXX";
    const std::filesystem::path folder = mkdtemp(name);
    const auto put = [&](const char* supply, const char* file, const char* text) {
        std::filesystem::create_directories(folder / supply);
        std::ofstream(folder / supply / file) << text << '\n';
    };

    CHECK(!read_battery((folder / "missing").string()));
    CHECK(!read_battery(folder.string()));

    // A gamepad's battery is not the Frame's.
    put("pad", "type", "Battery");
    put("pad", "scope", "Device");
    put("pad", "capacity", "11");
    CHECK(!read_battery(folder.string()));

    // As on the Frame: the charger's type is "Unknown".
    put("bat", "type", "Battery");
    put("bat", "capacity", "64");
    put("bat", "status", "Charging");
    put("charger", "type", "Unknown");
    put("charger", "online", "1");
    CHECK(read_battery(folder.string()) == (Battery{64, Battery::State::Charging, true}));

    put("bat", "status", "Discharging");
    CHECK(read_battery(folder.string()) == (Battery{64, Battery::State::Discharging, true}));
    put("charger", "online", "0");
    CHECK(read_battery(folder.string()) == (Battery{64, Battery::State::Discharging, false}));
    put("bat", "status", "Full");
    put("bat", "capacity", "100");
    CHECK(read_battery(folder.string()) == (Battery{100, Battery::State::Full, false}));

    std::filesystem::remove_all(folder);
    if (failures == 0) {
        std::cout << "battery tests passed\n";
    }
    return failures != 0;
}
