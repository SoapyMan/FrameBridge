#pragma once

#include <optional>
#include <string>
#include <vector>

namespace framebridge {

// The Frame's clipboard as one thing: setting it writes every place a
// Frame application can paste from, and a copy in any of them is reported
// once. Contents are never logged. Single-threaded: the owner polls fds()
// and calls process() when any is readable, and maintain() now and then.
class Clipboard {
  public:
    virtual ~Clipboard() = default;
    virtual std::vector<int> fds() const = 0;
    virtual void process() = 0;
    // Reconnects lost displays and finds new ones; cheap to call each second.
    virtual void maintain() = 0;
    // A copy made by a Frame application since the last call.
    virtual std::optional<std::string> take_change() = 0;
    // Takes the clipboard with `text`; it stays until another application
    // copies or this object goes away.
    virtual void set(const std::string& text) = 0;
    // Whether copies are read at all. Off by default: with sync toward the
    // PC off, nothing reads other applications' clipboard.
    virtual void set_watch(bool watch) = 0;
    // For status lines: which displays are connected, never contents.
    virtual std::string describe() const = 0;
};

} // namespace framebridge
