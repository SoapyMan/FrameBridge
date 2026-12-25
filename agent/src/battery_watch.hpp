#pragma once

#include "battery.hpp"

#include <cstdint>
#include <string>
#include <vector>

namespace framebridge {

// When to warn about the charge: at the percentage the user chose and once
// more when nearly empty, by the same rules as the PC's BatteryWatch.
class BatteryWarner {
  public:
    // 1 for the first warning, 2 for the second, 0 for nothing new. `now` in
    // seconds.
    int update(const Battery& battery, int low_percent, double now);
    static int very_low_percent(int low_percent) { return low_percent > 10 ? 10 : 5; }

  private:
    int warned_level_{};
    int warned_at_{};
    double plugged_since_{-1}; // -1: not plugged in
};

// What the PC leaves on the Frame for the time it isn't connected: its
// battery settings, and the two warnings drawn in the user's language, as
// the agent draws no text. In ~/.local/share/framebridge/battery.
struct BatteryStore {
    struct Settings {
        bool notify{true};
        int low_percent{20};
        int sleep_minutes{}; // off the head on battery; 0, until a PC says otherwise: never
    };
    struct Picture {
        int width{}, height{};
        std::vector<unsigned char> rgba; // empty: there is none
    };

    explicit BatteryStore(std::string folder = default_folder()) : folder_(std::move(folder)) {}
    Settings settings() const;
    void save(const Settings& settings) const;
    // `level`: 1 or 2, as BatteryWarner's. The bytes are a BANNER payload:
    // u16 width, u16 height (LE), RGBA rows.
    Picture picture(int level) const;
    void save_picture(int level, const unsigned char* payload, std::uint32_t length) const;
    static bool parse(const unsigned char* payload, std::size_t length, Picture& picture);

  private:
    static std::string default_folder();
    void write(const std::string& name, const std::string& data) const;
    std::string read(const std::string& name) const;
    std::string folder_;
};

// framebridge-agent --watch-battery: shows the warnings in VR and puts a
// headset left awake to sleep, for as long as it runs, with or without a PC.
// SIGUSR1 asks it to sleep now. Returns only on an error.
int watch_battery();

} // namespace framebridge
