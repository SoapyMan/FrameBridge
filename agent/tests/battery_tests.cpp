#include "battery.hpp"
#include "battery_watch.hpp"
#include "sleep.hpp"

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

    // The warnings, by the same rules as the PC's.
    using State = Battery::State;
    // A reading a second, so the time on the charger is their number.
    double now = 0;
    const auto levels = [&now](framebridge::BatteryWarner& warner, int low, State state, std::initializer_list<int> percents) {
        std::string said;
        for (const int percent : percents) {
            if (const int level = warner.update({percent, state, state != State::Discharging}, low, now++)) {
                said += std::to_string(level) + "@" + std::to_string(percent) + " ";
            }
        }
        return said;
    };
    framebridge::BatteryWarner warner;
    CHECK(levels(warner, 20, State::Discharging, {30, 21, 20, 19, 11, 10, 9, 5}) == "1@20 2@10 ");
    CHECK(levels(warner, 20, State::Charging, {5, 6, 14}).empty());
    CHECK(levels(warner, 20, State::Discharging, {14, 13, 10}) == "1@14 2@10 ");
    framebridge::BatteryWarner cable;
    CHECK(levels(cable, 10, State::Discharging, {11, 10, 9}) == "1@10 ");
    CHECK(levels(cable, 10, State::Charging, {9, 10}).empty());
    CHECK(levels(cable, 10, State::Discharging, {10, 9, 5}) == "2@5 ");

    // Half a minute on the charger, and unplugged at the same percentage.
    framebridge::BatteryWarner again;
    CHECK(levels(again, 20, State::Discharging, {19}) == "1@19 ");
    CHECK(levels(again, 20, State::Charging, {19}).empty());
    now += 30;
    CHECK(levels(again, 20, State::Charging, {19}).empty());
    CHECK(levels(again, 20, State::Discharging, {19, 18}) == "1@19 ");

    // Sleep after 15 minutes idle; used, charged or woken, it starts anew.
    framebridge::SleepRule rule;
    CHECK(!rule.due(true, 15, 0) && !rule.due(true, 15, 899) && rule.due(true, 15, 900));
    rule.postpone(960);
    CHECK(!rule.due(true, 15, 959) && rule.due(true, 15, 960));
    CHECK(!rule.due(false, 15, 1000) && !rule.due(true, 15, 1001) && !rule.due(true, 15, 1900) && rule.due(true, 15, 1901));
    rule.restart();
    CHECK(!rule.due(true, 15, 1902) && !rule.due(true, 15, 2801) && rule.due(true, 15, 2802));
    CHECK(!rule.due(true, 0, 99999)); // switched off

    // What the PC leaves is read back; a picture of the wrong size is not kept.
    const framebridge::BatteryStore store((folder / "store").string());
    CHECK(store.settings().notify && store.settings().low_percent == 20);
    store.save({false, 35, 15});
    CHECK(!store.settings().notify && store.settings().low_percent == 35 && store.settings().sleep_minutes == 15);
    const unsigned char picture[] = {2, 0, 1, 0, 1, 2, 3, 4, 5, 6, 7, 8};
    CHECK(store.picture(1).rgba.empty());
    store.save_picture(1, picture, sizeof picture - 1);
    CHECK(store.picture(1).rgba.empty());
    store.save_picture(1, picture, sizeof picture);
    CHECK(store.picture(1).width == 2 && store.picture(1).height == 1 && store.picture(1).rgba.size() == 8);
    CHECK(store.picture(2).rgba.empty());

    std::filesystem::remove_all(folder);
    if (failures == 0) {
        std::cout << "battery tests passed\n";
    }
    return failures != 0;
}
