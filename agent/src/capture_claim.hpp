#pragma once

#include <cerrno>
#include <csignal>
#include <cstdlib>
#include <fcntl.h>
#include <string>
#include <sys/file.h>
#include <sys/types.h>
#include <unistd.h>

namespace framebridge {

// Which PC the Frame listens to. Each has an agent of its own, and with two
// capturing at once their keys and motion would mix. A file all agents see
// names the one whose PC captured last; the others find out and let go.
class CaptureClaim {
  public:
    explicit CaptureClaim(std::string path = default_path(), pid_t self = ::getpid())
        : path_(std::move(path)), self_(self) {}
    ~CaptureClaim() { drop(); }
    CaptureClaim(const CaptureClaim&) = delete;
    CaptureClaim& operator=(const CaptureClaim&) = delete;

    // `only_if_free`: not from another agent that still runs. Where the file
    // can't be used every PC may capture, as if it were the only one.
    bool take(bool only_if_free) {
        const int fd = ::open(path_.c_str(), O_RDWR | O_CREAT | O_CLOEXEC | O_NOFOLLOW, 0600);
        if (fd < 0) {
            return true;
        }
        ::flock(fd, LOCK_EX);
        const pid_t owner = read(fd);
        const bool taken = owner > 0 && owner != self_ && (::kill(owner, 0) == 0 || errno == EPERM);
        held_ = !(taken && only_if_free);
        if (held_) {
            write(fd, std::to_string(self_));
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
        const pid_t owner = read(fd);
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
        if (read(fd) == self_) {
            write(fd, "");
        }
        ::close(fd);
    }

  private:
    static std::string default_path() {
        const char* runtime = std::getenv("XDG_RUNTIME_DIR");
        const std::string folder = runtime && *runtime ? runtime : "/run/user/" + std::to_string(::getuid());
        return folder + "/framebridge-capture";
    }
    static pid_t read(int fd) {
        char text[16]{};
        const auto got = ::pread(fd, text, sizeof text - 1, 0);
        return got > 0 ? static_cast<pid_t>(std::atoi(text)) : 0;
    }
    static void write(int fd, const std::string& text) {
        if (::ftruncate(fd, 0) != 0 || ::pwrite(fd, text.data(), text.size(), 0) < 0) {
            return; // nothing to be done: the old owner stays named
        }
    }

    std::string path_;
    pid_t self_;
    bool held_{};
};

} // namespace framebridge
