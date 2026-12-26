#pragma once

#include "capture_claim.hpp"
#include "battery.hpp"
#include "battery_watch.hpp"
#include "clipboard.hpp"
#include "console.hpp"
#include "key_sink.hpp"
#include "mouse_sink.hpp"
#include "vr_keyboard.hpp"
#include "xkb_layout.hpp"

#include <functional>
#include <memory>
#include <optional>
#include <string>

namespace framebridge {

enum class ClipboardMode { Off, ToFrame, ToPc, Both };

// One connected PC, over a pair of stream descriptors (ssh's stdin/stdout,
// or later an accepted socket). Runs until the peer closes, then returns.
// Held keys and buttons are released when the peer goes quiet, closes, or
// asks. The mouse device is made on the first mouse frame, so a PC that
// never sends one leaves no pointer device on the Frame.
class Session {
  public:
    // `laser`: the PC wants the SteamVR laser where there is one (SETTINGS
    // mouse=laser), else the system pointer.
    using MouseFactory = std::function<std::unique_ptr<MouseSink>(bool laser)>;
    // `keyboard`: SteamVR's keyboard, reported to the PC as it opens and
    // closes so the PC can take its own keyboard meanwhile; may be null.
    Session(int in, int out, KeySink& keys, Clipboard* clipboard, MouseFactory mouse = {},
            VrKeyboard* keyboard = nullptr);
    // 0 after an orderly close, non-zero after a protocol or I/O error.
    int run();

  private:
    bool handshake();
    bool dispatch(unsigned type, const unsigned char* payload, std::uint32_t length);
    void apply_settings(const std::string& lines);
    bool send(unsigned type, const void* payload, std::uint32_t length);
    bool status(int level, const std::string& text);
    bool write_all(const void* data, std::size_t size);
    MouseSink* mouse();
    void release_all();
    void move_mouse();
    bool send_panel(const VrKeyboard::State& state);
    bool send_picture_part();
    bool send_battery_change();
    int in_, out_;
    KeySink& keys_;
    ConsoleGuard console_;
    int console_away_{}; // as the PC was told
    Clipboard* clipboard_;
    MouseFactory make_mouse_;
    std::unique_ptr<MouseSink> mouse_;
    bool mouse_failed_{};
    bool mouse_laser_{true};
    int moved_x_{}, moved_y_{}; // motion of this read, not yet passed on
    bool captured_{};       // the PC types or points here now: every millisecond counts
    bool mouse_captured_{}; // the PC's mouse goes to this session now
    CaptureClaim claim_;
    bool taken_{}; // another PC captures: this one's input is dropped until it starts anew
    // The headset has just gone on: until then (seconds of this session) the
    // laser stays where the wearer looks, as the head is still settling.
    double centre_until_{};
    ClipboardMode mode_{ClipboardMode::Off};
    std::uint64_t clipboard_seq_{};
    VrKeyboard* keyboard_{};
    // A screenshot on its way to the PC, part by part so that keys and the
    // mouse are not held up by it.
    std::string picture_;
    std::size_t picture_sent_{};
    std::optional<Battery> battery_; // as the PC knows it
    BatteryStore battery_store_;     // for the watcher that outlives the session
    // The PC's layout on the Frame's X servers (SETTINGS layout=), put
    // back when the session ends.
    XkbLayout layout_;
};

} // namespace framebridge
