#include "xkb_layout.hpp"

#include <array>
#include <cstdio>
#include <fcntl.h>
#include <filesystem>
#include <iostream>
#include <spawn.h>
#include <sys/wait.h>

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

XkbLayout::XkbLayout(std::string sockets) : sockets_(std::move(sockets)) {}

XkbLayout::~XkbLayout() { restore(); }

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
    for (const auto& display : displays()) {
        if (!original_.contains(display)) {
            original_[display] = query_layout(display);
        }
        run_setxkbmap(display, layout);
    }
    current_ = layout;
    std::cerr << "framebridge-agent: layout " << layout << '\n';
    return true;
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
        std::cerr << "framebridge-agent: layout restored\n";
    }
    original_.clear();
    current_.clear();
    maintain();
}

} // namespace framebridge
