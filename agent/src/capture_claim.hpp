#pragma once

#include <cerrno>
#include <csignal>
#include <cstdint>
#include <cstdlib>
#include <ctime>
#include <fcntl.h>
#include <sstream>
#include <string>
#include <sys/file.h>
#include <sys/types.h>
#include <unistd.h>

namespace framebridge {

// Which PC the Frame listens to. Each has an agent of its own, and with two
// capturing at once their keys and motion would mix. A file all agents see
// names the one whose PC captures; the others find out and let go. It also
// remembers the PC last captured from by hand: when the headset goes on every
// PC captures by itself, and that one should have the Frame, not the fastest.
class CaptureClaim {
  public:
    explicit CaptureClaim(std::string path = default_path(), pid_t self = ::getpid(),
                          std::string client = default_client())
        : path_(std::move(path)), self_(self), client_(std::move(client)) {}
    ~CaptureClaim() { drop(); }
    CaptureClaim(const CaptureClaim&) = delete;
    CaptureClaim& operator=(const CaptureClaim&) = delete;

    // `only_if_free`: a capture nobody asked for by hand. It takes nothing
    // from another agent that still runs, unless that one captured by itself
    // just now and this PC is the last one used. Where the file can't be used
    // every PC may capture, as if it were the only one.
    bool take(bool only_if_free) {
        const int fd = ::open(path_.c_str(), O_RDWR | O_CREAT | O_CLOEXEC | O_NOFOLLOW, 0600);
        if (fd < 0) {
            return true;
        }
        ::flock(fd, LOCK_EX);
        State state = read(fd);
        const std::int64_t now = milliseconds();
        const bool taken = state.owner != self_ && runs(state.owner);
        const bool last_used = state.last == self_ ||
                               (!runs(state.last) && !client_.empty() && state.client == client_);
        const bool same_moment = state.by_itself != 0 && now - state.by_itself < same_moment_ms;
        held_ = !only_if_free || !taken || (last_used && same_moment);
        if (held_) {
            state.owner = self_;
            state.by_itself = only_if_free ? now : 0;
            if (!only_if_free || last_used) { // its agent may be a new one
                state.last = self_;
                state.client = client_;
            }
            write(fd, state);
        }
        ::close(fd); // unlocks
        return held_;
    }

    // Whether another PC has captured since take().
    bool lost() const {
        if (!held_) {
            return false;
        }
        const int fd = ::open(path_.c_str(), O_RDONLY | O_CLOEXEC | O_NOFOLLOW);
        if (fd < 0) {
            return false;
        }
        ::flock(fd, LOCK_SH);
        const pid_t owner = read(fd).owner;
        ::close(fd);
        return owner > 0 && owner != self_;
    }

    void drop() {
        if (!held_) {
            return;
        }
        held_ = false;
        const int fd = ::open(path_.c_str(), O_RDWR | O_CLOEXEC | O_NOFOLLOW);
        if (fd < 0) {
            return;
        }
        ::flock(fd, LOCK_EX);
        State state = read(fd);
        if (state.owner == self_) {
            state.owner = 0;
            state.by_itself = 0;
            write(fd, state);
        }
        ::close(fd);
    }

  private:
    // The PCs hear of the headset within a fraction of a second of each other.
    static constexpr std::int64_t same_moment_ms = 2000;

    struct State {
        pid_t owner{};            // the agent whose PC captures, 0: none
        pid_t last{};             // the agent whose PC was last used by hand
        std::int64_t by_itself{}; // when the owner captured by itself, 0: by hand
        std::string client;       // the address of `last`'s PC, for when it connects anew
    };

    static std::string default_path() {
        const char* runtime = std::getenv("XDG_RUNTIME_DIR");
        const std::string folder = runtime && *runtime ? runtime : "/run/user/" + std::to_string(::getuid());
        return folder + "/framebridge-capture";
    }
    static std::string default_client() {
        const char* connection = std::getenv("SSH_CONNECTION"); // address port address port
        std::string address;
        std::istringstream(connection ? connection : "") >> address;
        return address;
    }
    static std::int64_t milliseconds() {
        timespec now{};
        ::clock_gettime(CLOCK_BOOTTIME, &now);
        return static_cast<std::int64_t>(now.tv_sec) * 1000 + now.tv_nsec / 1000000;
    }
    static bool runs(pid_t agent) { return agent > 0 && (::kill(agent, 0) == 0 || errno == EPERM); }
    static State read(int fd) {
        char text[160]{};
        State state;
        if (::pread(fd, text, sizeof text - 1, 0) > 0) {
            std::istringstream(text) >> state.owner >> state.last >> state.by_itself >> state.client;
        }
        return state;
    }
    static void write(int fd, const State& state) {
        std::ostringstream text;
        text << state.owner << ' ' << state.last << ' ' << state.by_itself << ' ' << state.client;
        if (::ftruncate(fd, 0) != 0 || ::pwrite(fd, text.str().data(), text.str().size(), 0) < 0) {
            return; // nothing to be done: the old owner stays named
        }
    }

    std::string path_;
    pid_t self_;
    std::string client_;
    bool held_{};
};

} // namespace framebridge
