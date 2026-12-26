// framebridge-clipboard: the clipboard of a Linux desktop for FrameBridge,
// which starts it and talks to it over stdin and stdout. It ends with either.
//
// Both ways a message is a byte of type, four of length (little endian) and
// the content:
//   in   'T' text for the clipboard, 'P' a PNG for it, 'W' one byte: whether
//        to tell of copies
//   out  'T' a copy someone made, 'S' once, at the start: whose clipboard it is
//
// With Wayland it needs ext-data-control (KDE, wlroots). Where that is missing,
// and in an X session, it uses the display in DISPLAY; a Wayland desktop keeps
// that one's clipboard and its own the same. Contents are never logged.
#include "wayland_clipboard.hpp"
#include "x11_clipboard.hpp"

#include <cerrno>
#include <chrono>
#include <csignal>
#include <cstdint>
#include <cstdlib>
#include <iostream>
#include <memory>
#include <optional>
#include <poll.h>
#include <string>
#include <unistd.h>
#include <vector>

namespace {

using Clock = std::chrono::steady_clock;
constexpr std::size_t max_text = 1024 * 1024, max_picture = 64 * 1024 * 1024;

bool send(char type, const std::string& content) {
    std::string message(1, type);
    for (int shift = 0; shift < 32; shift += 8) {
        message += static_cast<char>(content.size() >> shift & 0xff);
    }
    message += content;
    for (std::size_t done = 0; done < message.size();) {
        const auto wrote = ::write(STDOUT_FILENO, message.data() + done, message.size() - done);
        if (wrote >= 0) {
            done += static_cast<std::size_t>(wrote);
        } else if (errno != EINTR) {
            return false;
        }
    }
    return true;
}

std::string variable(const char* name) {
    const char* value = std::getenv(name);
    return value ? value : "";
}

class Desktop {
  public:
    // False when there is no clipboard to be had.
    bool open() {
        if (auto socket = std::filesystem::path(variable("WAYLAND_DISPLAY")); !socket.empty()) {
            wayland_ = std::make_unique<framebridge::WaylandClipboard>(
                std::vector<std::filesystem::path>{std::filesystem::path(variable("XDG_RUNTIME_DIR")) / socket}, max_text);
            const auto until = Clock::now() + std::chrono::seconds(2);
            while (wayland_->describe().empty() && !wayland_->fds().empty() && Clock::now() < until) {
                pollfd ready{wayland_->fds().front(), POLLIN, 0};
                ::poll(&ready, 1, 50);
                wayland_->process();
            }
            if (!wayland_->describe().empty()) {
                return true;
            }
            wayland_.reset();
        }
        auto display = variable("DISPLAY");
        if (display.empty() || display[0] != ':') {
            return false;
        }
        display = display.substr(0, display.find('.')); // ":0.0" is a screen of ":0"
        x11_ = std::make_unique<framebridge::X11Clipboard>("/tmp/.X11-unix", max_text, display);
        return alive();
    }
    framebridge::Clipboard& board() {
        return wayland_ ? static_cast<framebridge::Clipboard&>(*wayland_) : *x11_;
    }
    // The desktop has gone, and the program with it.
    bool alive() { return !board().fds().empty(); }
    void set_picture(std::string png) {
        last_.reset();
        wayland_ ? wayland_->set_picture(std::move(png)) : x11_->set_picture(std::move(png));
    }
    void set_text(const std::string& text) {
        last_ = text;
        board().set(text);
    }
    // Desktops with a clipboard history offer our text again as their own.
    std::optional<std::string> take_change() {
        auto change = board().take_change();
        if (!change || change == last_) {
            return std::nullopt;
        }
        return last_ = change;
    }

  private:
    std::unique_ptr<framebridge::WaylandClipboard> wayland_;
    std::unique_ptr<framebridge::X11Clipboard> x11_;
    std::optional<std::string> last_;
};

// Does what a whole message at the start of `buffer` says and removes it.
// False at nonsense.
bool obey(std::string& buffer, Desktop& desktop) {
    while (buffer.size() >= 5) {
        std::uint32_t size = 0;
        for (int i = 0; i < 4; ++i) {
            size |= static_cast<std::uint32_t>(static_cast<unsigned char>(buffer[1 + i])) << (8 * i);
        }
        if (size > max_picture) {
            return false;
        }
        if (buffer.size() - 5 < size) {
            return true;
        }
        const char type = buffer[0];
        auto content = buffer.substr(5, size);
        buffer.erase(0, 5 + static_cast<std::size_t>(size));
        if (type == 'T') {
            desktop.set_text(content);
        } else if (type == 'P') {
            desktop.set_picture(std::move(content));
        } else if (type == 'W' && size == 1) {
            desktop.board().set_watch(content[0] != 0);
        } else {
            return false;
        }
    }
    return true;
}

} // namespace

int main() {
    std::signal(SIGPIPE, SIG_IGN);
    Desktop desktop;
    if (!desktop.open()) {
        std::cerr << "framebridge-clipboard: no clipboard that a program may watch\n";
        return 2;
    }
    if (!send('S', desktop.board().describe())) {
        return 0;
    }
    std::string buffer;
    auto maintained = Clock::now();
    for (;;) {
        std::vector<pollfd> waits{{STDIN_FILENO, POLLIN, 0}};
        for (const int fd : desktop.board().fds()) {
            waits.push_back({fd, POLLIN, 0});
        }
        ::poll(waits.data(), waits.size(), 1000);
        if (waits[0].revents) {
            char part[65536];
            const auto got = ::read(STDIN_FILENO, part, sizeof part);
            if (got == 0 || (got < 0 && errno != EINTR)) {
                return 0; // FrameBridge has ended
            }
            buffer.append(part, got > 0 ? static_cast<std::size_t>(got) : 0);
            if (!obey(buffer, desktop)) {
                return 1;
            }
        }
        desktop.board().process();
        if (Clock::now() - maintained > std::chrono::seconds(1)) {
            maintained = Clock::now();
            desktop.board().maintain();
        }
        if (auto change = desktop.take_change(); change && !send('T', *change)) {
            return 0;
        }
        if (!desktop.alive()) {
            return 3;
        }
    }
}
