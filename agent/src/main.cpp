// fk-remote-agent: receives physical keys and clipboard text from a PC over
// its standard input and output (normally an ssh session started by the PC
// helper) and gives the keys to a virtual keyboard on the Frame. Writes only
// protocol frames to stdout; everything else goes to stderr, and neither ever
// carries typed keys or clipboard contents.
#include "session.hpp"
#include "uinput_sink.hpp"
#include "version.hpp"
#include "x11_clipboard.hpp"

#include <cerrno>
#include <chrono>
#include <csignal>
#include <cstring>
#include <fcntl.h>
#include <iostream>
#include <linux/input.h>
#include <memory>
#include <string>
#include <sys/ioctl.h>
#include <thread>
#include <unistd.h>

namespace {

void usage() {
    std::cerr << "usage: fk-remote-agent [--stdio] [--keys uinput|none] [--no-clipboard]\n"
                 "       fk-remote-agent --self-test\n"
                 "       fk-remote-agent --version\n";
}

// Creates the virtual keyboard, grabs its own event node exclusively so no
// application or compositor gets the keys, presses and releases A, and checks
// that both arrived. Types nothing anywhere.
int self_test() {
    fkremote::UInputSink sink;
    std::filesystem::path node;
    int fd = -1;
    for (int attempt = 0; attempt < 50 && fd < 0; ++attempt) {
        node = sink.event_node();
        if (!node.empty()) {
            fd = ::open(node.c_str(), O_RDONLY | O_NONBLOCK | O_CLOEXEC);
        }
        if (fd < 0) {
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        }
    }
    if (fd < 0) {
        std::cerr << "self-test: cannot open the device's event node " << node << ": "
                  << std::strerror(errno) << '\n';
        return 1;
    }
    if (::ioctl(fd, EVIOCGRAB, 1) < 0) {
        std::cerr << "self-test: cannot grab " << node << ": " << std::strerror(errno) << '\n';
        ::close(fd);
        return 1;
    }
    sink.key(KEY_A, true);
    sink.key(KEY_A, false);
    bool down = false, up = false;
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(1);
    while (!(down && up) && std::chrono::steady_clock::now() < deadline) {
        input_event event{};
        if (::read(fd, &event, sizeof event) == sizeof event) {
            if (event.type == EV_KEY && event.code == KEY_A) {
                (event.value == 1 ? down : up) |= event.value <= 1;
            }
        } else {
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
    }
    ::ioctl(fd, EVIOCGRAB, 0);
    ::close(fd);
    std::cerr << "self-test: " << node << (down && up ? " delivered KEY_A down and up\n" : " FAILED\n");
    return down && up ? 0 : 1;
}

} // namespace

int main(int argc, char** argv) {
    std::signal(SIGPIPE, SIG_IGN); // a closed ssh shows as a failed write instead
    std::string keys = "uinput";
    bool clipboard = true;
    for (int i = 1; i < argc; ++i) {
        const std::string argument = argv[i];
        if (argument == "--stdio") {
            continue;
        } else if (argument == "--keys" && i + 1 < argc) {
            keys = argv[++i];
        } else if (argument == "--no-clipboard") {
            clipboard = false;
        } else if (argument == "--self-test") {
            try {
                return self_test();
            } catch (const std::exception& error) {
                std::cerr << "self-test: " << error.what() << '\n';
                return 1;
            }
        } else if (argument == "--version") {
            std::cout << "fk-remote-agent " << fkremote::agent_version << '\n';
            return 0;
        } else {
            usage();
            return 64;
        }
    }
    try {
        std::unique_ptr<fkremote::KeySink> sink;
        if (keys == "uinput") {
            sink = std::make_unique<fkremote::UInputSink>();
        } else if (keys == "none") {
            sink = std::make_unique<fkremote::NullSink>();
        } else {
            usage();
            return 64;
        }
        std::unique_ptr<fkremote::Clipboard> board;
        if (clipboard) {
            board = std::make_unique<fkremote::X11Clipboard>();
        }
        fkremote::Session session(STDIN_FILENO, STDOUT_FILENO, *sink, board.get());
        return session.run();
    } catch (const std::exception& error) {
        std::cerr << "fk-remote-agent: " << error.what() << '\n';
        return 1;
    }
}
