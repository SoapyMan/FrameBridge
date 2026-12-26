#pragma once

#include <cstdint>
#include <optional>
#include <string>
#include <vector>

namespace framebridge {

// Whether a keyboard is open on the Frame, and for whom: SteamVR's own,
// from its global KeyboardOpened/KeyboardClosed events, or Full Keyboard's
// panel, from its overlay's visibility. Both through the public OpenVR API
// as a background application. libopenvr_api.so is
// loaded at run time, so the agent still runs where SteamVR isn't; without
// a running SteamVR it retries every few seconds. Reads no text, and
// changes nothing in SteamVR or Steam.
class VrKeyboard {
  public:
    struct State {
        bool operator==(const State&) const = default;
        bool open{};
        // The overlay key it opened for ("" for a scene app or for Full
        // Keyboard): it tells a Steam stream (steamlink_openvr-overlay)
        // from the rest.
        std::string overlay;
    };
    // `banner_key`: the overlay set_banner() uses. SteamVR lets only one
    // process have an overlay of a given key.
    explicit VrKeyboard(const char* banner_key = "org.framebridge.capture");
    ~VrKeyboard();
    VrKeyboard(const VrKeyboard&) = delete;
    VrKeyboard& operator=(const VrKeyboard&) = delete;

    // Reads pending events; never blocks. The new state when it changed.
    std::optional<State> poll(double now);
    const State& state() const { return state_; }
    // Whether the headset is on: SteamVR's activity level for it shows user
    // interaction (Idle and Standby mean it is off). Empty until known.
    std::optional<bool> worn() const { return worn_; }
    // The headset's change since the last call, if any.
    std::optional<bool> take_worn_change();
    // Whether a motion controller is on, FrameBridge's own laser aside.
    bool controllers_on() const;
    // SteamVR's activity level number, for --watch-vr-keyboard.
    int activity() const { return activity_; }
    bool connected() const { return connected_; }
    // Whether the device with this serial is the dashboard's laser pointer
    // (false too while the shown dashboard has none): empty when unknown (no
    // SteamVR, no such device, the dashboard hidden).
    std::optional<bool> is_dashboard_pointer(const char* serial);
    // Whether the dashboard is open with no pointer and no controller to
    // give it one.
    bool is_pointer_lost() const;
    // Dashboard, pointer and each controller's hand, for --watch-vr-keyboard.
    std::string describe_pointer();
    // A picture to show in front of the wearer, below their gaze, while the
    // PC's keyboard is captured: RGBA rows, width * height * 4 bytes. Empty
    // hides it. Kept, and shown again, across SteamVR restarts.
    void set_banner(int width, int height, std::vector<unsigned char> rgba);
    // A picture of what the wearer sees, through SteamVR's own screenshots.
    // Without `camera`, black takes the place of the room the headset's
    // cameras show. Ignored while one is being taken.
    void request_screenshot(bool camera);
    bool screenshot_busy() const { return shot_ != Shot::None; }
    // Carries the request on; never blocks. The PNG once it is there, empty
    // when SteamVR gave none.
    std::optional<std::string> take_screenshot(double now);

  private:
    // Wanted: asked for; Backdrop: black is up, waiting for it to be drawn;
    // Taking: SteamVR writes the file.
    enum class Shot { None, Wanted, Backdrop, Taking };
    bool ask_for_screenshot();
    bool show_backdrop();
    void hide_backdrop();
    void remove_screenshot_files();
    bool load();
    void connect(double now);
    void disconnect();
    bool panel_visible(double now);
    void apply_banner();

    void* library_{};
    bool load_failed_{};
    bool connected_{};
    double next_try_{};
    void* system_{};  // vr::IVRSystem*, valid while connected_
    void* overlay_{}; // vr::IVROverlay*, may be null
    State steam_;            // SteamVR's keyboard, as its events say
    State state_;            // what poll() reports
    double closed_since_{-1}; // when both keyboards were last seen closed
    std::uint64_t panel_{};  // Full Keyboard's overlay handle, 0 unknown
    double next_find_{};
    std::optional<bool> worn_;
    bool worn_changed_{};
    int activity_{-1};
    double next_worn_check_{};
    std::string banner_key_;
    std::uint64_t banner_{};             // our overlay, 0 until made
    std::vector<unsigned char> banner_rgba_; // empty: hidden
    int banner_width_{}, banner_height_{};
    bool banner_dirty_{};  // the overlay doesn't show banner_rgba_ yet
    bool banner_failed_{}; // SteamVR refused the overlay: not asked again
    Shot shot_{Shot::None};
    bool shot_camera_{true};
    double shot_until_{};       // when the phase ends, or is given up
    std::uint64_t backdrop_{};  // the black overlay, 0 while there is none
};

} // namespace framebridge
