#pragma once

#include "wayland_clipboard.hpp"
#include "x11_clipboard.hpp"

namespace framebridge {

// Everything a Frame application can copy to or paste from: Gamescope's X
// displays and the Desktop. A copy in one goes to the PC, not to the others.
class FrameClipboard : public Clipboard {
  public:
    std::vector<int> fds() const override {
        auto all = x11_.fds();
        const auto more = desktop_.fds();
        all.insert(all.end(), more.begin(), more.end());
        return all;
    }
    void process() override {
        x11_.process();
        desktop_.process();
    }
    void maintain() override {
        x11_.maintain();
        desktop_.maintain();
    }
    std::optional<std::string> take_change() override {
        auto change = x11_.take_change();
        if (auto other = desktop_.take_change()) {
            change = std::move(other);
        }
        if (!change || change == last_) {
            return std::nullopt; // Plasma's clipboard history offers our text again as its own
        }
        last_ = change;
        return change;
    }
    void set(const std::string& text) override {
        last_ = text;
        x11_.set(text);
        desktop_.set(text);
    }
    void set_watch(bool watch) override {
        x11_.set_watch(watch);
        desktop_.set_watch(watch);
    }
    std::string describe() const override {
        const auto desktop = desktop_.describe();
        return x11_.describe() + (desktop.empty() ? "" : ", " + desktop);
    }

  private:
    X11Clipboard x11_;
    WaylandClipboard desktop_;
    std::optional<std::string> last_; // last text seen either way, to drop echoes; never logged
};

} // namespace framebridge
