#include "battery_watch.hpp"

#include "framebridge_protocol.h"
#include "sleep.hpp"
#include "vr_keyboard.hpp"

#include <algorithm>
#include <chrono>
#include <csignal>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <iterator>
#include <sstream>
#include <thread>

namespace framebridge {

int BatteryWarner::update(const Battery& battery, int low_percent, double now) {
    // Taken off the charger still low, it warns again: at once after some
    // time there or two percent more, but not for a loose cable's blinks.
    constexpr double charged_seconds = 10;
    if (battery.plugged && plugged_since_ < 0) {
        plugged_since_ = now;
    }
    const bool charged = !battery.plugged && plugged_since_ >= 0 && now - plugged_since_ >= charged_seconds;
    if (!battery.plugged) {
        plugged_since_ = -1;
    }
    if (charged || battery.percent >= warned_at_ + 2) {
        warned_level_ = 0;
    }
    if (battery.state != Battery::State::Discharging) {
        return 0;
    }
    const int level = battery.percent <= very_low_percent(low_percent) ? 2 : battery.percent <= low_percent ? 1 : 0;
    if (level <= warned_level_) {
        return 0;
    }
    warned_level_ = level;
    warned_at_ = battery.percent;
    return level;
}

std::string BatteryStore::default_folder() {
    const char* home = std::getenv("HOME");
    return std::string(home ? home : ".") + "/.local/share/framebridge/battery";
}

std::string BatteryStore::read(const std::string& name) const {
    std::ifstream file(folder_ + "/" + name, std::ios::binary);
    return {std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
}

void BatteryStore::write(const std::string& name, const std::string& data) const {
    if (read(name) == data) {
        return; // the PC says the same at every connection
    }
    std::error_code error;
    std::filesystem::create_directories(folder_, error);
    // Renamed into place: the watcher never reads half a file.
    const auto path = folder_ + "/" + name;
    std::ofstream(path + ".new", std::ios::binary) << data;
    std::filesystem::rename(path + ".new", path, error);
    if (error) {
        std::cerr << "framebridge-agent: battery settings not saved: " << error.message() << '\n';
    }
}

BatteryStore::Settings BatteryStore::settings() const {
    Settings settings;
    std::istringstream lines(read("settings"));
    for (std::string line; std::getline(lines, line);) {
        if (line.rfind("notify=", 0) == 0) {
            settings.notify = line.substr(7) == "1";
        } else if (line.rfind("low=", 0) == 0) {
            settings.low_percent = std::clamp(std::atoi(line.c_str() + 4), 5, 95);
        } else if (line.rfind("sleep=", 0) == 0) {
            settings.sleep_minutes = std::clamp(std::atoi(line.c_str() + 6), 0, 24 * 60);
        }
    }
    return settings;
}

void BatteryStore::save(const Settings& settings) const {
    write("settings", std::string("notify=") + (settings.notify ? "1" : "0") +
                          "\nlow=" + std::to_string(settings.low_percent) +
                          "\nsleep=" + std::to_string(settings.sleep_minutes) + "\n");
}

bool BatteryStore::parse(const unsigned char* payload, std::size_t length, Picture& picture) {
    if (length < 4) {
        return false;
    }
    const std::size_t width = fbr_get_u16(payload), height = fbr_get_u16(payload + 2);
    if (width == 0 || height == 0 || length != 4 + 4 * width * height) {
        return false;
    }
    picture = {static_cast<int>(width), static_cast<int>(height), {payload + 4, payload + length}};
    return true;
}

BatteryStore::Picture BatteryStore::picture(int level) const {
    const auto data = read(level == 2 ? "very-low.rgba" : "low.rgba");
    Picture picture;
    parse(reinterpret_cast<const unsigned char*>(data.data()), data.size(), picture);
    return picture;
}

void BatteryStore::save_picture(int level, const unsigned char* payload, std::uint32_t length) const {
    Picture checked;
    if ((level == 1 || level == 2) && parse(payload, length, checked)) {
        write(level == 2 ? "very-low.rgba" : "low.rgba", std::string(payload, payload + length));
    }
}

namespace {
volatile std::sig_atomic_t sleep_asked;
} // namespace

int watch_battery() {
    std::signal(SIGUSR1, [](int) { sleep_asked = 1; });
    using Clock = std::chrono::steady_clock;
    constexpr double battery_every_seconds = 5, shown_seconds = 5;
    // An overlay of its own: a session's capture banner may be up as well.
    VrKeyboard vr("org.framebridge.battery");
    const BatteryStore store;
    BatteryWarner warner;
    SleepRule rule;
    FrameUse use;
    bool on_battery = false;
    double asleep = seconds_asleep();
    int waiting = 0; // the warning to show once the headset is on
    double next_battery = 0, hide_at = -1;
    const auto start = Clock::now();
    for (;;) {
        const double now = std::chrono::duration<double>(Clock::now() - start).count();
        vr.poll(now);
        const auto settings = store.settings();
        if (const double total = seconds_asleep(); total > asleep + 1) {
            asleep = total;
            rule.restart();
        }
        if (sleep_asked) {
            sleep_asked = 0;
            const bool off = vr.connected() && !vr.worn().value_or(true);
            std::cerr << "framebridge-agent: asked to sleep: "
                      << (!off ? "the headset is on" : suspend_frame() ? "going" : "refused") << '\n';
        }
        // Standby, not just worn(): it is off beyond doubt.
        constexpr int standby = 3;
        if (rule.due(vr.connected() && vr.activity() == standby && on_battery, settings.sleep_minutes, now)) {
            if (use.busy(now)) {
                rule.postpone(now + 60);
            } else {
                std::cerr << "framebridge-agent: left awake, " << (suspend_frame() ? "going to sleep" : "sleep refused")
                          << '\n';
                rule.postpone(now + 300);
            }
        }
        if (now >= next_battery) {
            next_battery = now + battery_every_seconds;
            if (const auto battery = read_battery()) {
                on_battery = battery->state == Battery::State::Discharging && !battery->plugged;
                if (const int level = warner.update(*battery, settings.low_percent, now); level > 0) {
                    waiting = settings.notify ? level : 0;
                }
                if (battery->state != Battery::State::Discharging) {
                    waiting = 0; // on the charger by now
                }
            }
        }
        if (waiting > 0 && vr.connected() && vr.worn().value_or(false)) {
            auto picture = store.picture(waiting);
            std::cerr << "framebridge-agent: battery warning " << waiting << '\n';
            waiting = 0;
            if (!picture.rgba.empty()) {
                vr.set_banner(picture.width, picture.height, std::move(picture.rgba));
                hide_at = now + shown_seconds;
            }
        }
        if (hide_at >= 0 && now >= hide_at) {
            vr.set_banner(0, 0, {});
            hide_at = -1;
        }
        std::this_thread::sleep_for(std::chrono::seconds(1));
    }
}

} // namespace framebridge
