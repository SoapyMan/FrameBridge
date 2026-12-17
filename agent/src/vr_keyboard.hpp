#pragma once

#include <cstdint>
#include <optional>
#include <string>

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
    VrKeyboard();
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
    // SteamVR's activity level number, for --watch-vr-keyboard.
    int activity() const { return activity_; }
    bool connected() const { return connected_; }
    // Whether the device with this serial is the dashboard's laser pointer
    // (false too while the shown dashboard has none): empty when unknown (no
    // SteamVR, no such device, the dashboard hidden).
    std::optional<bool> is_dashboard_pointer(const char* serial);
    // The hand that holds the dashboard's pointer: "left", "right" or ""
    // (none, a device without a hand, no SteamVR).
    std::string pointer_hand();
    // Dashboard, pointer and each controller's hand, for --watch-vr-keyboard.
    std::string describe_pointer();

  private:
    bool load();
    void connect(double now);
    void disconnect();
    bool panel_visible(double now);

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
};

} // namespace framebridge
