#pragma once

#include <cstdint>
#include <filesystem>
#include <fstream>
#include <set>
#include <string>
#include <sys/stat.h>
#include <unistd.h>

namespace framebridge {

// Ctrl+Alt+F1…F12 switches the Frame to another text console. SteamOS then
// goes on in the headset, but no keyboard reaches it any more, so such keys
// are not passed on. When another console is shown all the same, they are:
// Ctrl+Alt with the own one's number is the way back.
class ConsoleGuard {
  public:
    virtual ~ConsoleGuard() = default;

    // Whether to drop this key; sees every one of them.
    bool drops(std::uint16_t code, bool down) {
        if (is_ctrl(code) || is_alt(code)) {
            down ? (void)held_.insert(code) : (void)held_.erase(code);
            return false;
        }
        const bool function = (code >= 59 && code <= 68) || code == 87 || code == 88;
        return function && down && any(is_ctrl) && any(is_alt) && away() == 0;
    }
    void release_all() { held_.clear(); }

    // 0 while the user's console is shown, or when that can't be told; else
    // the number of the user's.
    virtual int away() const {
        std::ifstream file("/sys/class/tty/tty0/active");
        std::string shown;
        if (!std::getline(file, shown) || owned("/dev/" + shown)) {
            return 0;
        }
        // Logging in on a console makes it the user's.
        for (int number = 1; number <= 12; ++number) {
            if (owned("/dev/tty" + std::to_string(number))) {
                return number;
            }
        }
        return 0;
    }

  private:
    static bool is_ctrl(std::uint16_t code) { return code == 29 || code == 97; }
    static bool is_alt(std::uint16_t code) { return code == 56 || code == 100; }
    bool any(bool (*kind)(std::uint16_t)) const {
        for (const auto code : held_) {
            if (kind(code)) {
                return true;
            }
        }
        return false;
    }
    static bool owned(const std::filesystem::path& path) {
        struct stat about{};
        return ::stat(path.c_str(), &about) == 0 && about.st_uid == ::getuid();
    }
    std::set<std::uint16_t> held_;
};

} // namespace framebridge
