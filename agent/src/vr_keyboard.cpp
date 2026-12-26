#include "vr_keyboard.hpp"

#include "openvr.h"

#include <cstdlib>
#include <string>
#include <dlfcn.h>
#include <fstream>
#include <iostream>
#include <iterator>
#include <unistd.h>

namespace framebridge {
namespace {

using InitFn = decltype(&vr::VR_InitInternal2);
using ShutdownFn = decltype(&vr::VR_ShutdownInternal);
using InterfaceFn = decltype(&vr::VR_GetGenericInterface);

InitFn init_fn;
ShutdownFn shutdown_fn;
InterfaceFn interface_fn;

constexpr double retry_seconds = 5;
// Full Keyboard (org.framekeyboard.panel) replaces SteamVR's keyboard by
// closing it right after it opens and showing its panel: a close is told
// only after this long, so that swap doesn't release the PC's keyboard.
constexpr double close_delay_seconds = 0.3;
constexpr const char* panel_key = "org.framekeyboard.panel";
// How the serials of our driver's controllers start: the mouse's laser and
// the helper that frees the dashboard's pointer.
constexpr const char* own_serials = "framebridge-";
// Where the banner hangs, relative to the headset: centred, a little below
// the gaze and far enough to read without refocusing.
constexpr float banner_metres_wide = 0.32f;
constexpr float banner_down = -0.16f, banner_ahead = -0.8f;
// The black that hides the cameras' view: behind every window, and wide
// enough for the whole field of view there.
constexpr const char* backdrop_key = "org.framebridge.backdrop";
constexpr float backdrop_metres_wide = 1000, backdrop_ahead = -100;
constexpr double backdrop_seconds = 0.1; // for SteamVR to draw it
constexpr double screenshot_seconds = 4; // it takes about 0.3 s

// In memory, readable by this user only. SteamVR adds ".png" and wants a
// second name, which a one-eye picture leaves unused.
std::string screenshot_path() {
    const char* folder = std::getenv("XDG_RUNTIME_DIR");
    return folder && *folder ? std::string(folder) + "/framebridge-eye-" + std::to_string(::getpid()) : "";
}

// A PNG ends with its IEND chunk: until then SteamVR is still writing.
bool complete_png(const std::string& data) {
    return data.size() > 20 && data.compare(0, 4, "\x89PNG") == 0 &&
           data.compare(data.size() - 8, 4, "IEND") == 0;
}

vr::IVRSystem* system_of(void* p) { return static_cast<vr::IVRSystem*>(p); }

// SteamVR gives a name to one program only, and each PC has an agent of its own.
std::string own_key(const char* key) { return std::string(key) + '.' + std::to_string(::getpid()); }
} // namespace

VrKeyboard::VrKeyboard(const char* banner_key) : banner_key_(own_key(banner_key)) {}

VrKeyboard::~VrKeyboard() {
    remove_screenshot_files();
    disconnect();
    if (library_) {
        ::dlclose(library_);
    }
}

bool VrKeyboard::load() {
    if (library_) {
        return true;
    }
    if (load_failed_) {
        return false;
    }
    // The Frame's SteamVR ships its client library here; FRAMEBRIDGE_OPENVR
    // names another (a desktop SteamVR, say).
    const char* candidates[] = {std::getenv("FRAMEBRIDGE_OPENVR"),
                                "/opt/steamvr/bin/linuxarm64/libopenvr_api.so",
                                "/opt/steamvr/bin/linux64/libopenvr_api.so"};
    for (const char* path : candidates) {
        if (!path) {
            continue;
        }
        library_ = ::dlopen(path, RTLD_NOW | RTLD_LOCAL);
        if (library_) {
            break;
        }
    }
    if (library_) {
        init_fn = reinterpret_cast<InitFn>(::dlsym(library_, "VR_InitInternal2"));
        shutdown_fn = reinterpret_cast<ShutdownFn>(::dlsym(library_, "VR_ShutdownInternal"));
        interface_fn = reinterpret_cast<InterfaceFn>(::dlsym(library_, "VR_GetGenericInterface"));
        if (init_fn && shutdown_fn && interface_fn) {
            return true;
        }
        ::dlclose(library_);
        library_ = nullptr;
    }
    load_failed_ = true;
    std::cerr << "framebridge-agent: no OpenVR library, SteamVR's keyboard is not watched\n";
    return false;
}

void VrKeyboard::connect(double now) {
    next_try_ = now + retry_seconds;
    if (!load()) {
        return;
    }
    // Background: never starts SteamVR, and fails while it isn't running.
    vr::EVRInitError error = vr::VRInitError_None;
    init_fn(&error, vr::VRApplication_Background, nullptr);
    if (error != vr::VRInitError_None) {
        return;
    }
    system_ = interface_fn(vr::IVRSystem_Version, &error);
    if (!system_ || error != vr::VRInitError_None) {
        shutdown_fn();
        system_ = nullptr;
        return;
    }
    error = vr::VRInitError_None;
    overlay_ = interface_fn(vr::IVROverlay_Version, &error);
    if (error != vr::VRInitError_None) {
        overlay_ = nullptr;
    }
    connected_ = true;
    std::cerr << "framebridge-agent: watching SteamVR's keyboard\n";
    banner_dirty_ = !banner_rgba_.empty(); // a new SteamVR has none of ours
}

void VrKeyboard::disconnect() {
    if (connected_) {
        shutdown_fn();
    }
    connected_ = false;
    system_ = overlay_ = nullptr;
    panel_ = 0;
    banner_ = backdrop_ = 0; // SteamVR drops an application's overlays with it
    steam_ = {};
    // Without SteamVR nobody knows: never a reason to release, nor to keep.
    activity_ = -1;
}

void VrKeyboard::set_banner(int width, int height, std::vector<unsigned char> rgba) {
    banner_width_ = width;
    banner_height_ = height;
    banner_rgba_ = std::move(rgba);
    banner_dirty_ = true;
    apply_banner();
}

void VrKeyboard::apply_banner() {
    if (!banner_dirty_ || !connected_ || !overlay_ || banner_failed_) {
        return;
    }
    // Nobody sees it with the headset off, and it must not be sent then:
    // SteamVR reads the pixels from this process's memory when it next draws,
    // and its compositor may crash if the process has gone by that time. Kept
    // until the headset is on.
    if (!banner_rgba_.empty() && activity_ != vr::k_EDeviceActivityLevel_UserInteraction &&
        activity_ != vr::k_EDeviceActivityLevel_UserInteraction_Timeout) {
        return;
    }
    banner_dirty_ = false;
    auto* overlay = static_cast<vr::IVROverlay*>(overlay_);
    if (banner_rgba_.empty()) {
        if (banner_) {
            overlay->HideOverlay(banner_);
        }
        return;
    }
    if (!banner_) {
        const auto error = overlay->CreateOverlay(banner_key_.c_str(), "FrameBridge", &banner_);
        if (error != vr::VROverlayError_None) {
            std::cerr << "framebridge-agent: no banner in VR: " << overlay->GetOverlayErrorNameFromEnum(error)
                      << '\n';
            banner_ = 0;
            banner_failed_ = true;
            return;
        }
        overlay->SetOverlayWidthInMeters(banner_, banner_metres_wide);
        overlay->SetOverlaySortOrder(banner_, 100); // above the dashboard's own
        // Follows the head: a row-major 3x4, identity rotation, so the
        // banner faces the wearer.
        vr::HmdMatrix34_t place{};
        place.m[0][0] = place.m[1][1] = place.m[2][2] = 1;
        place.m[1][3] = banner_down;
        place.m[2][3] = banner_ahead;
        overlay->SetOverlayTransformTrackedDeviceRelative(banner_, vr::k_unTrackedDeviceIndex_Hmd, &place);
    }
    const auto error = overlay->SetOverlayRaw(banner_, banner_rgba_.data(), static_cast<std::uint32_t>(banner_width_),
                                              static_cast<std::uint32_t>(banner_height_), 4);
    if (error != vr::VROverlayError_None) {
        std::cerr << "framebridge-agent: banner not shown: " << overlay->GetOverlayErrorNameFromEnum(error) << '\n';
        return;
    }
    overlay->ShowOverlay(banner_);
}

void VrKeyboard::request_screenshot(bool camera) {
    if (shot_ == Shot::None) {
        shot_ = Shot::Wanted;
        shot_camera_ = camera;
    }
}

std::optional<std::string> VrKeyboard::take_screenshot(double now) {
    if (shot_ == Shot::None) {
        return std::nullopt;
    }
    const auto finish = [this](std::string png) {
        hide_backdrop();
        remove_screenshot_files();
        shot_ = Shot::None;
        return png;
    };
    // With the headset off SteamVR draws nothing, and would answer only when
    // it is on again.
    if (!connected_ || !worn_.value_or(false)) {
        return finish("");
    }
    if (shot_ == Shot::Wanted && !shot_camera_ && show_backdrop()) {
        shot_ = Shot::Backdrop;
        shot_until_ = now + backdrop_seconds;
        return std::nullopt;
    }
    if (shot_ == Shot::Wanted || (shot_ == Shot::Backdrop && now >= shot_until_)) {
        if (!ask_for_screenshot()) {
            return finish("");
        }
        shot_ = Shot::Taking;
        shot_until_ = now + screenshot_seconds;
        return std::nullopt;
    }
    if (shot_ == Shot::Taking) {
        std::ifstream file(screenshot_path() + ".png", std::ios::binary);
        if (file) {
            hide_backdrop(); // drawn by now: only the writing is left
            std::string png((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
            if (complete_png(png)) {
                return finish(std::move(png));
            }
        }
        if (now >= shot_until_) {
            std::cerr << "framebridge-agent: SteamVR wrote no screenshot\n";
            return finish("");
        }
    }
    return std::nullopt;
}

bool VrKeyboard::ask_for_screenshot() {
    const auto path = screenshot_path();
    vr::EVRInitError error = vr::VRInitError_None;
    auto* screenshots = static_cast<vr::IVRScreenshots*>(interface_fn(vr::IVRScreenshots_Version, &error));
    if (path.empty() || !screenshots || error != vr::VRInitError_None) {
        std::cerr << "framebridge-agent: no screenshots here\n";
        return false;
    }
    remove_screenshot_files();
    vr::ScreenshotHandle_t handle{};
    const auto result = screenshots->RequestScreenshot(&handle, vr::VRScreenshotType_Mono, path.c_str(),
                                                       (path + "-vr").c_str());
    if (result != vr::VRScreenshotError_None) {
        std::cerr << "framebridge-agent: SteamVR refused a screenshot: " << static_cast<int>(result) << '\n';
        return false;
    }
    return true;
}

// False when the picture is taken without it: a running VR application
// would be hidden too, and shows its own world rather than the room.
bool VrKeyboard::show_backdrop() {
    vr::EVRInitError error = vr::VRInitError_None;
    auto* applications = static_cast<vr::IVRApplications*>(interface_fn(vr::IVRApplications_Version, &error));
    auto* overlay = static_cast<vr::IVROverlay*>(overlay_);
    if (!overlay || !applications || error != vr::VRInitError_None || applications->GetCurrentSceneProcessId() != 0) {
        return false;
    }
    if (overlay->CreateOverlay(own_key(backdrop_key).c_str(), "FrameBridge", &backdrop_) != vr::VROverlayError_None) {
        backdrop_ = 0;
        return false;
    }
    overlay->SetOverlayWidthInMeters(backdrop_, backdrop_metres_wide);
    overlay->SetOverlaySortOrder(backdrop_, 0);
    vr::HmdMatrix34_t place{};
    place.m[0][0] = place.m[1][1] = place.m[2][2] = 1;
    place.m[2][3] = backdrop_ahead;
    overlay->SetOverlayTransformTrackedDeviceRelative(backdrop_, vr::k_unTrackedDeviceIndex_Hmd, &place);
    std::vector<unsigned char> black(8 * 8 * 4);
    for (std::size_t alpha = 3; alpha < black.size(); alpha += 4) {
        black[alpha] = 255;
    }
    if (overlay->SetOverlayRaw(backdrop_, black.data(), 8, 8, 4) != vr::VROverlayError_None ||
        overlay->ShowOverlay(backdrop_) != vr::VROverlayError_None) {
        hide_backdrop();
        return false;
    }
    return true;
}

void VrKeyboard::hide_backdrop() {
    if (backdrop_ && connected_ && overlay_) {
        static_cast<vr::IVROverlay*>(overlay_)->DestroyOverlay(backdrop_);
    }
    backdrop_ = 0;
}

void VrKeyboard::remove_screenshot_files() {
    if (const auto path = screenshot_path(); !path.empty()) {
        ::unlink((path + ".png").c_str());
        ::unlink((path + "-vr.png").c_str());
    }
}

std::optional<bool> VrKeyboard::is_dashboard_pointer(const char* serial) {
    if (!connected_ || !overlay_) {
        return std::nullopt;
    }
    auto* overlay = static_cast<vr::IVROverlay*>(overlay_);
    // Shown with no pointer at all, the dashboard waits for a trigger: the
    // laser's own press takes it.
    if (!overlay->IsDashboardVisible()) {
        return std::nullopt;
    }
    const auto pointer = overlay->GetPrimaryDashboardDevice();
    for (vr::TrackedDeviceIndex_t index = 0; index < vr::k_unMaxTrackedDeviceCount; ++index) {
        char value[64]{};
        vr::ETrackedPropertyError error{};
        system_of(system_)->GetStringTrackedDeviceProperty(index, vr::Prop_SerialNumber_String, value,
                                                           sizeof value, &error);
        if (error == vr::TrackedProp_Success && std::string(value) == serial) {
            return pointer == index;
        }
    }
    return std::nullopt;
}

bool VrKeyboard::is_pointer_lost() const {
    if (!connected_ || !overlay_ || controllers_on()) {
        return false;
    }
    auto* overlay = static_cast<vr::IVROverlay*>(overlay_);
    return overlay->IsDashboardVisible() && overlay->GetPrimaryDashboardDevice() == vr::k_unTrackedDeviceIndexInvalid;
}

std::string VrKeyboard::describe_pointer() {
    if (!connected_ || !overlay_) {
        return "no SteamVR";
    }
    auto* overlay = static_cast<vr::IVROverlay*>(overlay_);
    auto* system = system_of(system_);
    std::string text = std::string("dashboard ") + (overlay->IsDashboardVisible() ? "shown" : "hidden") +
                       ", pointer " + std::to_string(static_cast<int>(overlay->GetPrimaryDashboardDevice()));
    for (vr::TrackedDeviceIndex_t index = 1; index < vr::k_unMaxTrackedDeviceCount; ++index) {
        if (system->GetTrackedDeviceClass(index) == vr::TrackedDeviceClass_Controller) {
            text += ", " + std::to_string(index) + (system->IsTrackedDeviceConnected(index) ? "" : " (off)") +
                    " hand " + std::to_string(system->GetControllerRoleForTrackedDeviceIndex(index));
        }
    }
    return text;
}

bool VrKeyboard::controllers_on() const {
    if (!connected_) {
        return false;
    }
    auto* system = system_of(system_);
    for (vr::TrackedDeviceIndex_t index = 1; index < vr::k_unMaxTrackedDeviceCount; ++index) {
        if (system->GetTrackedDeviceClass(index) != vr::TrackedDeviceClass_Controller ||
            !system->IsTrackedDeviceConnected(index)) {
            continue;
        }
        char serial[64]{};
        system->GetStringTrackedDeviceProperty(index, vr::Prop_SerialNumber_String, serial, sizeof serial, nullptr);
        if (std::string(serial).rfind(own_serials, 0) != 0) {
            return true;
        }
    }
    return false;
}

std::optional<bool> VrKeyboard::take_worn_change() {
    if (!worn_changed_) {
        return std::nullopt;
    }
    worn_changed_ = false;
    return worn_;
}

bool VrKeyboard::panel_visible(double now) {
    auto* overlay = static_cast<vr::IVROverlay*>(overlay_);
    if (!overlay) {
        return false;
    }
    if (panel_ == 0) {
        if (now < next_find_) {
            return false;
        }
        next_find_ = now + 1;
        vr::VROverlayHandle_t handle = vr::k_ulOverlayHandleInvalid;
        if (overlay->FindOverlay(panel_key, &handle) != vr::VROverlayError_None ||
            handle == vr::k_ulOverlayHandleInvalid) {
            return false;
        }
        panel_ = handle;
    }
    // A handle from a Full Keyboard that has since quit is unknown now:
    // look for the next one.
    char key[vr::k_unVROverlayMaxKeyLength]{};
    vr::EVROverlayError error = vr::VROverlayError_None;
    overlay->GetOverlayKey(panel_, key, sizeof key, &error);
    if (error != vr::VROverlayError_None || std::string(key) != panel_key) {
        panel_ = 0;
        return false;
    }
    return overlay->IsOverlayVisible(panel_);
}

std::optional<VrKeyboard::State> VrKeyboard::poll(double now) {
    const State before = state_;
    if (!connected_ && now >= next_try_) {
        connect(now);
    }
    apply_banner();
    vr::VREvent_t event{};
    while (connected_ && system_of(system_)->PollNextEvent(&event, sizeof event)) {
        switch (event.eventType) {
        case vr::VREvent_Quit:
            // SteamVR is going: let it, and look for the next one later.
            system_of(system_)->AcknowledgeQuit_Exiting();
            disconnect();
            next_try_ = now + retry_seconds;
            break;
        case vr::VREvent_KeyboardOpened_Global: {
            steam_.open = true;
            steam_.overlay.clear();
            const auto handle = event.data.keyboard.overlayHandle;
            if (overlay_ && handle != vr::k_ulOverlayHandleInvalid) {
                char key[vr::k_unVROverlayMaxKeyLength]{};
                vr::EVROverlayError error = vr::VROverlayError_None;
                static_cast<vr::IVROverlay*>(overlay_)->GetOverlayKey(handle, key, sizeof key, &error);
                if (error == vr::VROverlayError_None) {
                    steam_.overlay = key;
                }
            }
            break;
        }
        case vr::VREvent_KeyboardClosed_Global:
            steam_ = {};
            break;
        default:
            break;
        }
    }
    if (connected_ && now >= next_worn_check_) {
        next_worn_check_ = now + 0.25;
        const int level = system_of(system_)->GetTrackedDeviceActivityLevel(vr::k_unTrackedDeviceIndex_Hmd);
        activity_ = level;
        // On the Frame, taking the headset off reads Idle at once and
        // Standby about 5 s later; only user interaction means it is on.
        const bool worn = level == vr::k_EDeviceActivityLevel_UserInteraction ||
                          level == vr::k_EDeviceActivityLevel_UserInteraction_Timeout;
        if (worn_ != worn) {
            worn_ = worn;
            worn_changed_ = true;
        }
    }
    State now_open = steam_;
    if (!now_open.open && connected_ && panel_visible(now)) {
        now_open.open = true;
    }
    if (now_open.open) {
        closed_since_ = -1;
        state_ = now_open;
    } else if (state_.open) {
        if (closed_since_ < 0) {
            closed_since_ = now;
        }
        if (now - closed_since_ >= close_delay_seconds || !connected_) {
            state_ = {};
        }
    }
    if (state_ == before) {
        return std::nullopt;
    }
    return state_;
}

} // namespace framebridge
