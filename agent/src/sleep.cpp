#include "sleep.hpp"

#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <ctime>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <string>

namespace framebridge {
namespace {

// Bytes in and out over all interfaces.
std::uint64_t network_bytes() {
    std::uint64_t sum = 0;
    std::error_code error;
    for (const auto& entry : std::filesystem::directory_iterator("/sys/class/net", error)) {
        if (entry.path().filename() == "lo") {
            continue;
        }
        for (const char* name : {"rx_bytes", "tx_bytes"}) {
            std::uint64_t bytes = 0;
            std::ifstream(entry.path() / "statistics" / name) >> bytes;
            sum += bytes;
        }
    }
    return sum;
}

// SSH connections that received something in the last minutes. A PC that
// went away without closing its connection stays in the list for hours.
int live_ssh_connections() {
    constexpr long recent_ms = 3 * 60 * 1000;
    std::FILE* pipe = ::popen("ss -Htin state established '( sport = :22 )' 2>/dev/null", "r");
    if (!pipe) {
        return 0;
    }
    int count = 0;
    char line[1024];
    while (std::fgets(line, sizeof line, pipe)) {
        const std::string text = line;
        if (const auto at = text.find("lastrcv:"); at != std::string::npos) {
            count += std::atol(text.c_str() + at + 8) < recent_ms;
        }
    }
    ::pclose(pipe);
    return count;
}

// FrameBridge's own: agents serving a PC, the watcher aside.
int sessions() {
    int count = 0;
    std::error_code error;
    for (const auto& entry : std::filesystem::directory_iterator("/proc", error)) {
        std::ifstream file(entry.path() / "cmdline", std::ios::binary);
        const std::string line((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        const auto program = line.substr(0, line.find('\0'));
        count += program.ends_with("framebridge-agent") && line.find("--watch-") == std::string::npos;
    }
    return count;
}

} // namespace

bool SleepRule::due(bool idle, int minutes, double now) {
    if (!idle) {
        idle_since_ = -1;
        return false;
    }
    if (idle_since_ < 0) {
        idle_since_ = now;
    }
    return minutes > 0 && now - idle_since_ >= minutes * 60.0 && now >= not_before_;
}

bool FrameUse::busy(double now) {
    constexpr double busy_bytes_per_second = 100 * 1024; // lying idle, it is about 1 KB
    const auto bytes = network_bytes();
    const double seconds = now - at_;
    // Without an earlier reading nobody knows: the next call tells.
    const bool first = at_ < 0 || seconds > 180;
    const bool stream = !first && bytes > bytes_ &&
                        static_cast<double>(bytes - bytes_) / std::max(seconds, 1.0) > busy_bytes_per_second;
    bytes_ = bytes;
    at_ = now;
    return first || stream || live_ssh_connections() > sessions();
}

double seconds_asleep() {
    timespec with{}, without{};
    ::clock_gettime(CLOCK_BOOTTIME, &with);
    ::clock_gettime(CLOCK_MONOTONIC, &without);
    return static_cast<double>(with.tv_sec - without.tv_sec) +
           static_cast<double>(with.tv_nsec - without.tv_nsec) / 1e9;
}

bool suspend_frame() {
    return std::system("busctl --system call org.freedesktop.login1 /org/freedesktop/login1 "
                       "org.freedesktop.login1.Manager Suspend b false >/dev/null 2>&1") == 0;
}

} // namespace framebridge
