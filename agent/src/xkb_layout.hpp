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
    explicit XkbLayout(std::string sockets = "/tmp/.X11-unix");
    ~XkbLayout();
    XkbLayout(const XkbLayout&) = delete;
    XkbLayout& operator=(const XkbLayout&) = delete;

    // An XKB layout name such as "us", "ru" or "de(nodeadkeys)"; anything
    // else is refused. Never waits for setxkbmap.
    bool set(const std::string& layout);
    // Puts back each display's own layout; waits for it.
    void restore();
    // Reaps finished setxkbmap runs.
    void maintain();
    static bool valid(const std::string& layout);

  private:
    std::vector<std::string> displays() const;
    std::string sockets_;
    std::string current_;
    std::map<std::string, std::string> original_; // display -> layout before us
};

} // namespace framebridge
