#include "vr_keyboard.hpp"

#include "openvr.h"

#include <cstdlib>
#include <string>
#include <dlfcn.h>
#include <iostream>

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

vr::IVRSystem* system_of(void* p) { return static_cast<vr::IVRSystem*>(p); }

} // namespace

VrKeyboard::VrKeyboard() = default;

VrKeyboard::~VrKeyboard() {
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
}

void VrKeyboard::disconnect() {
    if (connected_) {
        shutdown_fn();
    }
    connected_ = false;
    system_ = overlay_ = nullptr;
    panel_ = 0;
    steam_ = {};
    // Without SteamVR nobody knows: never a reason to release, nor to keep.
    activity_ = -1;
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

std::string VrKeyboard::pointer_hand() {
    if (!connected_ || !overlay_) {
        return "";
    }
    const auto pointer = static_cast<vr::IVROverlay*>(overlay_)->GetPrimaryDashboardDevice();
    if (pointer == vr::k_unTrackedDeviceIndexInvalid) {
        return "";
    }
    switch (system_of(system_)->GetControllerRoleForTrackedDeviceIndex(pointer)) {
    case vr::TrackedControllerRole_LeftHand:
        return "left";
    case vr::TrackedControllerRole_RightHand:
        return "right";
    default:
        return "";
    }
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
