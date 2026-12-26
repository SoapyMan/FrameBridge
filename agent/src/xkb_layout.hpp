#pragma once

#include <map>
#include <string>
#include <vector>

namespace framebridge {

// The keyboard layout of the Frame's X servers (Gamescope's Xwayland :0 for
// Steam and :1 for apps), which turns uinput's key codes into characters:
// set to the PC's layout so its keys type that language. Runs setxkbmap;
// each display's layout before the first change comes back on restore().
class XkbLayout {
  public:
    explicit XkbLayout(std::string sockets = "/tmp/.X11-unix", std::string kept = default_kept());
    ~XkbLayout();
    XkbLayout(const XkbLayout&) = delete;
    XkbLayout& operator=(const XkbLayout&) = delete;

    // An XKB layout name such as "us", "ru" or "de(nodeadkeys)"; anything
    // else is refused. Never waits for setxkbmap.
    bool set(const std::string& layout);
    // Puts back each display's own layout; waits for it.
    void restore();
    // Leaves the layouts to another PC's agent, which puts back the same ones.
    void leave();
    // Reaps finished setxkbmap runs.
    void maintain();
    static bool valid(const std::string& layout);

  private:
    static std::string default_kept();
    std::map<std::string, std::string> read_kept() const;
    void write_kept() const;
    std::vector<std::string> displays() const;
    std::string sockets_;
    std::string kept_; // file with original_, for the agents of other PCs
    std::string current_;
    std::map<std::string, std::string> original_; // display -> layout before us
};

} // namespace framebridge
