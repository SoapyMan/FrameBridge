#pragma once

#include "clipboard.hpp"

#include <filesystem>
#include <memory>
#include <string>
#include <vector>

namespace framebridge {

// The clipboard of the Frame's Desktop: Plasma runs as a nested session with
// a Wayland server of its own, apart from Gamescope's X displays. It is
// reached through ext-data-control, the protocol for clipboard managers. The
// Desktop's own X display would not do: KWin links that to the clipboard only
// while an X window is active.
//
// Nothing here waits for the server: what it sends is handled in process().
class WaylandClipboard : public Clipboard {
  public:
    // `sessions`: folders to look for "wayland-*" sockets in, or such a socket.
    explicit WaylandClipboard(std::vector<std::filesystem::path> sessions = {default_session()},
                              std::size_t max_bytes = 1024 * 1024);
    ~WaylandClipboard() override;
    std::vector<int> fds() const override;
    void process() override;
    void maintain() override;
    std::optional<std::string> take_change() override;
    void set(const std::string& text) override;
    void set_picture(std::string png);
    std::string describe() const override;
    void set_watch(bool watch) override { watch_ = watch; }

    static std::filesystem::path default_session();

    struct Server;

  private:
    void connect(const std::filesystem::path& socket);
    void offer_owned();
    std::vector<std::filesystem::path> sessions_;
    std::size_t max_bytes_;
    bool watch_{};
    std::vector<std::unique_ptr<Server>> servers_;
    std::string owned_;                 // what is offered; never logged
    bool picture_{};                    // it is a PNG, not text
    std::optional<std::string> change_; // the newest unreported copy
};

} // namespace framebridge
