#pragma once

#include "clipboard.hpp"

#include <chrono>
#include <filesystem>
#include <map>
#include <memory>
#include <set>
#include <string>
#include <vector>

namespace framebridge {

// CLIPBOARD on every X display Gamescope runs: :0 for Steam, :1 for the
// applications it starts. Gamescope copies neither to the other, so set()
// owns both, and a copy on either is reported. Copies owned by Full
// Keyboard itself (its per-character Moonlight route and dictation paste)
// are skipped, recognized by the owner's process name through XRes.
class X11Clipboard : public Clipboard {
  public:
    explicit X11Clipboard(std::filesystem::path sockets = "/tmp/.X11-unix",
                          std::size_t max_bytes = 1024 * 1024);
    ~X11Clipboard() override;
    std::vector<int> fds() const override;
    void process() override;
    void maintain() override;
    std::optional<std::string> take_change() override;
    void set(const std::string& text) override;
    std::string describe() const override;
    void set_watch(bool watch) override { watch_ = watch; }

    struct Display;

  private:
    bool connect(const std::string& name);
    void handle(Display& display);
    std::filesystem::path sockets_;
    std::size_t max_bytes_;
    bool watch_{};
    std::vector<std::unique_ptr<Display>> displays_;
    // Displays that turned us down, by name, and when to ask again.
    struct Refusal {
        std::filesystem::file_time_type socket;
        std::chrono::steady_clock::time_point until;
    };
    std::map<std::string, Refusal> refused_;
    std::string owned_;                  // what set() offers; never logged
    std::optional<std::string> change_;  // the newest unreported copy
    std::optional<std::string> last_;    // last text seen either way, to drop echoes
};

} // namespace framebridge
