#include "xkb_layout.hpp"

#include <array>
#include <cstdio>
#include <cstdlib>
#include <fcntl.h>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <spawn.h>
#include <sys/wait.h>
#include <unistd.h>

extern char** environ;

namespace framebridge {
namespace {

// setxkbmap -query on `display`: its "layout:" line, or "" when unreadable.
std::string query_layout(const std::string& display) {
    const std::string command = "setxkbmap -display " + display + " -query 2>/dev/null";
    FILE* pipe = ::popen(command.c_str(), "r");
    if (!pipe) {
        return {};
    }
    std::string layout;
    std::array<char, 256> line{};
    while (std::fgets(line.data(), line.size(), pipe)) {
        std::string text = line.data();
        if (text.rfind("layout:", 0) == 0) {
            const auto start = text.find_first_not_of(" \t", 7);
            const auto end = text.find_last_not_of(" \t\r\n");
            if (start != std::string::npos && end >= start) {
                layout = text.substr(start, end - start + 1);
            }
        }
    }
    ::pclose(pipe);
    return XkbLayout::valid(layout) ? layout : std::string();
}

pid_t run_setxkbmap(const std::string& display, const std::string& layout) {
    std::string program = "setxkbmap", display_flag = "-display", layout_flag = "-layout";
    std::string display_arg = display, layout_arg = layout;
    char* argv[] = {program.data(), display_flag.data(), display_arg.data(), layout_flag.data(),
                    layout_arg.data(), nullptr};
    pid_t pid = -1;
    posix_spawn_file_actions_t actions;
    posix_spawn_file_actions_init(&actions);
    // Its warning about Xwayland is noise on the PC's log.
    posix_spawn_file_actions_addopen(&actions, 2, "/dev/null", O_WRONLY, 0);
    if (posix_spawnp(&pid, "setxkbmap", &actions, nullptr, argv, environ) != 0) {
        pid = -1;
    }
    posix_spawn_file_actions_destroy(&actions);
    return pid;
}

} // namespace

XkbLayout::XkbLayout(std::string sockets, std::string kept)
    : sockets_(std::move(sockets)), kept_(std::move(kept)) {}

XkbLayout::~XkbLayout() { restore(); }

std::string XkbLayout::default_kept() {
    const char* runtime = std::getenv("XDG_RUNTIME_DIR");
    const std::string folder = runtime && *runtime ? runtime : "/run/user/" + std::to_string(::getuid());
    return folder + "/framebridge-layouts";
}

// Lines of a display and its layout.
std::map<std::string, std::string> XkbLayout::read_kept() const {
    std::map<std::string, std::string> kept;
    std::ifstream file(kept_);
    std::string display, layout;
    while (file >> display >> layout) {
        if (valid(layout)) {
            kept[display] = layout;
        }
    }
    return kept;
}

void XkbLayout::write_kept() const {
    std::ofstream file(kept_, std::ios::trunc);
    for (const auto& [display, layout] : original_) {
        if (!layout.empty()) {
            file << display << ' ' << layout << '\n';
        }
    }
}

bool XkbLayout::valid(const std::string& layout) {
    if (layout.empty() || layout.size() > 64) {
        return false;
    }
    for (const char c : layout) {
        const bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-' ||
                        c == '(' || c == ')' || c == ',';
        if (!ok) {
            return false;
        }
    }
    return true;
}

std::vector<std::string> XkbLayout::displays() const {
    // Gamescope's own two; a Desktop session's KWin display has an auth
    // file we lack and is left alone.
    std::vector<std::string> found;
    for (const char* number : {"0", "1"}) {
        std::error_code error;
        if (std::filesystem::exists(std::filesystem::path(sockets_) / (std::string("X") + number), error)) {
            found.push_back(std::string(":") + number);
        }
    }
    return found;
}

bool XkbLayout::set(const std::string& layout) {
    if (!valid(layout)) {
        return false;
    }
    if (layout == current_) {
        return true;
    }
    // Of a display that another PC's agent has set, the file has its own.
    const auto found = displays();
    const auto kept = read_kept();
    for (const auto& display : found) {
        if (!original_.contains(display)) {
            const auto known = kept.find(display);
            original_[display] = known != kept.end() ? known->second : query_layout(display);
        }
    }
    write_kept();
    for (const auto& display : found) {
        run_setxkbmap(display, layout);
    }
    current_ = layout;
    std::cerr << "framebridge-agent: layout " << layout << '\n';
    return true;
}

void XkbLayout::leave() {
    original_.clear();
    current_.clear();
}

void XkbLayout::maintain() {
    while (::waitpid(-1, nullptr, WNOHANG) > 0) {
    }
}

void XkbLayout::restore() {
    for (const auto& [display, layout] : original_) {
        if (layout.empty()) {
            continue;
        }
        const pid_t pid = run_setxkbmap(display, layout);
        if (pid > 0) {
            ::waitpid(pid, nullptr, 0);
        }
    }
    if (!original_.empty()) {
        ::unlink(kept_.c_str());
        std::cerr << "framebridge-agent: layout restored\n";
    }
    original_.clear();
    current_.clear();
    maintain();
}

} // namespace framebridge
