// FrameBridge's SteamVR driver, probe stage: one controller whose ray starts
// below the wearer's head and points where it is told, so SteamVR draws its
// own laser and the dashboard and overlays take its trigger as a click.
//
// Control: line commands on a unix socket, $XDG_RUNTIME_DIR/framebridge-laser.sock
// (0600, the user's own), read on SteamVR's frame thread without blocking:
//   show 0|1           the controller is connected and tracked, or not
//   center             straight ahead is where the head looks now
//   aim <yaw> <pitch>  degrees from straight ahead (yaw left +, pitch up +)
//   move <dyaw> <dpitch>
//   trigger 0|1
//   hand left|right    the hand it takes on the next show (laser-role by default)
// Nothing here reads or sends keys; a failure leaves SteamVR running without
// this controller.
#include <openvr_driver.h>

#include <cerrno>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <string>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/un.h>
#include <unistd.h>
#include <vector>

namespace {

constexpr double pi = 3.14159265358979323846;

void log(const std::string& text) {
    if (vr::VRDriverLog()) {
        vr::VRDriverLog()->Log(("framebridge: " + text).c_str());
    }
}

std::string socket_path() {
    const char* runtime = std::getenv("XDG_RUNTIME_DIR");
    std::string folder = runtime && *runtime ? runtime : "/run/user/" + std::to_string(::getuid());
    return folder + "/framebridge-laser.sock";
}

// Which hand SteamVR should take the controller for: ~/.config/framebridge/laser-role
// holding left, right or optout; right when absent.
vr::ETrackedControllerRole configured_role() {
    const char* home = std::getenv("HOME");
    if (!home) {
        return vr::TrackedControllerRole_RightHand;
    }
    FILE* file = std::fopen((std::string(home) + "/.config/framebridge/laser-role").c_str(), "r");
    if (!file) {
        return vr::TrackedControllerRole_RightHand;
    }
    char word[32]{};
    const bool read = std::fscanf(file, "%31s", word) == 1;
    std::fclose(file);
    if (read && std::strcmp(word, "left") == 0) {
        return vr::TrackedControllerRole_LeftHand;
    }
    if (read && std::strcmp(word, "optout") == 0) {
        return vr::TrackedControllerRole_OptOut;
    }
    return vr::TrackedControllerRole_RightHand;
}

vr::HmdQuaternion_t axis_angle(double x, double y, double z, double angle) {
    const double s = std::sin(angle / 2);
    return {std::cos(angle / 2), x * s, y * s, z * s};
}

vr::HmdQuaternion_t multiply(const vr::HmdQuaternion_t& a, const vr::HmdQuaternion_t& b) {
    return {a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z, a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x, a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w};
}

class LaserController : public vr::ITrackedDeviceServerDriver {
  public:
    vr::EVRInitError Activate(uint32_t id) override {
        id_ = id;
        const auto container = vr::VRProperties()->TrackedDeviceToPropertyContainer(id);
        auto* properties = vr::VRProperties();
        properties->SetStringProperty(container, vr::Prop_ModelNumber_String, "FrameBridge mouse laser");
        properties->SetStringProperty(container, vr::Prop_ManufacturerName_String, "FrameBridge");
        properties->SetStringProperty(container, vr::Prop_TrackingSystemName_String, "framebridge");
        properties->SetStringProperty(container, vr::Prop_SerialNumber_String, "framebridge-laser");
        // The Frame controller's own input profile, so SteamVR's default
        // bindings for the dashboard and overlays apply to this trigger too.
        properties->SetStringProperty(container, vr::Prop_ControllerType_String, "frame_controller");
        properties->SetStringProperty(container, vr::Prop_InputProfilePath_String,
                                      "{frame_controller}/input/frame_controller_profile.json");
        // No hand while hidden: the real controllers keep theirs.
        properties->SetInt32Property(container, vr::Prop_ControllerRoleHint_Int32, vr::TrackedControllerRole_OptOut);
        auto* input = vr::VRDriverInput();
        input->CreateBooleanComponent(container, "/input/trigger/click", &trigger_click_);
        input->CreateBooleanComponent(container, "/input/trigger/touch", &trigger_touch_);
        input->CreateScalarComponent(container, "/input/trigger/value", &trigger_value_,
                                     vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
        log("controller active");
        return vr::VRInitError_None;
    }
    void Deactivate() override { id_ = vr::k_unTrackedDeviceIndexInvalid; }
    void EnterStandby() override {}
    void* GetComponent(const char*) override { return nullptr; }
    void DebugRequest(const char*, char* response, uint32_t size) override {
        if (size > 0) {
            response[0] = 0;
        }
    }
    vr::DriverPose_t GetPose() override { return pose_; }

    void command(const std::string& line) {
        double a = 0, b = 0;
        int flag = 0;
        if (std::sscanf(line.c_str(), "show %d", &flag) == 1) {
            if (shown_ != (flag != 0)) {
                shown_ = flag != 0;
                if (!shown_) {
                    set_trigger(false);
                }
                hand_pending_ = true; // after the pose that (dis)connects it
            }
        } else if (line == "center") {
            yaw0_ = head_yaw_;
            yaw_ = pitch_ = 0;
        } else if (std::sscanf(line.c_str(), "aim %lf %lf", &a, &b) == 2) {
            yaw_ = a * pi / 180;
            pitch_ = b * pi / 180;
        } else if (std::sscanf(line.c_str(), "move %lf %lf", &a, &b) == 2) {
            yaw_ += a * pi / 180;
            pitch_ += b * pi / 180;
        } else if (line == "hand left") {
            hand_ = vr::TrackedControllerRole_LeftHand;
        } else if (line == "hand right") {
            hand_ = vr::TrackedControllerRole_RightHand;
        } else if (std::sscanf(line.c_str(), "trigger %d", &flag) == 1) {
            set_trigger(flag != 0 && shown_);
        }
        pitch_ = std::fmax(-1.4, std::fmin(1.4, pitch_));
    }

    void run_frame() {
        if (id_ == vr::k_unTrackedDeviceIndexInvalid) {
            return;
        }
        vr::TrackedDevicePose_t head{};
        vr::VRServerDriverHost()->GetRawTrackedDevicePoses(0, &head, 1);
        vr::DriverPose_t pose{};
        pose.qWorldFromDriverRotation.w = 1;
        pose.qDriverFromHeadRotation.w = 1;
        pose.qRotation.w = 1;
        if (head.bPoseIsValid) {
            const auto& m = head.mDeviceToAbsoluteTracking.m;
            // The head looks along its -Z: its yaw about world up.
            head_yaw_ = std::atan2(m[0][2], m[2][2]);
            if (!centered_) {
                yaw0_ = head_yaw_;
                centered_ = true;
            }
            const double yaw = yaw0_ + yaw_;
            // From a little below and ahead of the eyes, so the ray shows.
            pose.vecPosition[0] = m[0][3] - 0.1 * std::sin(yaw);
            pose.vecPosition[1] = m[1][3] - 0.25;
            pose.vecPosition[2] = m[2][3] - 0.1 * std::cos(yaw);
            pose.qRotation = multiply(axis_angle(0, 1, 0, yaw), axis_angle(1, 0, 0, pitch_));
        }
        pose.poseIsValid = shown_ && head.bPoseIsValid;
        pose.deviceIsConnected = shown_;
        pose.result = pose.poseIsValid ? vr::TrackingResult_Running_OK : vr::TrackingResult_Running_OutOfRange;
        pose_ = pose;
        vr::VRServerDriverHost()->TrackedDevicePoseUpdated(id_, pose_, sizeof pose_);
        if (hand_pending_) {
            hand_pending_ = false;
            claim_hand(shown_);
        }
    }

  private:
    // Shown, the laser takes its hand (hand_, from laser-role or `hand`) so the
    // dashboard's laser bindings and pointer come to it; hidden, it gives the
    // hand back to the real controller.
    void claim_hand(bool claim) {
        if (id_ == vr::k_unTrackedDeviceIndexInvalid) {
            return;
        }
        const auto container = vr::VRProperties()->TrackedDeviceToPropertyContainer(id_);
        vr::VRProperties()->SetInt32Property(container, vr::Prop_ControllerRoleHint_Int32,
                                             claim ? hand_ : vr::TrackedControllerRole_OptOut);
        vr::VREvent_Data_t data{};
        vr::VRServerDriverHost()->VendorSpecificEvent(id_, vr::VREvent_TrackedDeviceRoleChanged, data, 0);
        log(claim ? "hand claimed" : "hand released");
    }

    void set_trigger(bool down) {
        auto* input = vr::VRDriverInput();
        input->UpdateBooleanComponent(trigger_click_, down, 0);
        input->UpdateBooleanComponent(trigger_touch_, down, 0);
        input->UpdateScalarComponent(trigger_value_, down ? 1.0f : 0.0f, 0);
    }

    uint32_t id_ = vr::k_unTrackedDeviceIndexInvalid;
    vr::VRInputComponentHandle_t trigger_click_{}, trigger_touch_{}, trigger_value_{};
    vr::DriverPose_t pose_{};
    bool shown_{}, centered_{}, hand_pending_{};
    vr::ETrackedControllerRole hand_{configured_role()};
    double head_yaw_{}, yaw0_{}, yaw_{}, pitch_{};
};

class Provider : public vr::IServerTrackedDeviceProvider {
  public:
    vr::EVRInitError Init(vr::IVRDriverContext* context) override {
        VR_INIT_SERVER_DRIVER_CONTEXT(context);
        open_socket();
        if (!vr::VRServerDriverHost()->TrackedDeviceAdded("framebridge-laser", vr::TrackedDeviceClass_Controller,
                                                         &controller_)) {
            log("controller not added");
        }
        return vr::VRInitError_None;
    }
    void Cleanup() override {
        for (const int fd : clients_) {
            ::close(fd);
        }
        clients_.clear();
        if (listener_ >= 0) {
            ::close(listener_);
            ::unlink(path_.c_str());
        }
        listener_ = -1;
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
    }
    const char* const* GetInterfaceVersions() override { return vr::k_InterfaceVersions; }
    void RunFrame() override {
        read_commands();
        controller_.run_frame();
        vr::VREvent_t event{};
        while (vr::VRServerDriverHost()->PollNextEvent(&event, sizeof event)) {
        }
    }
    bool ShouldBlockStandbyMode() override { return false; }
    void EnterStandby() override {}
    void LeaveStandby() override {}

  private:
    void open_socket() {
        path_ = socket_path();
        sockaddr_un address{};
        address.sun_family = AF_UNIX;
        if (path_.size() >= sizeof address.sun_path) {
            log("socket path too long");
            return;
        }
        std::memcpy(address.sun_path, path_.c_str(), path_.size() + 1);
        listener_ = ::socket(AF_UNIX, SOCK_STREAM | SOCK_NONBLOCK | SOCK_CLOEXEC, 0);
        if (listener_ < 0) {
            log("no socket");
            return;
        }
        ::unlink(path_.c_str());
        const auto mask = ::umask(0177);
        const bool bound = ::bind(listener_, reinterpret_cast<sockaddr*>(&address), sizeof address) == 0 &&
                           ::listen(listener_, 4) == 0;
        ::umask(mask);
        if (!bound) {
            log(std::string("socket not bound: ") + std::strerror(errno));
            ::close(listener_);
            listener_ = -1;
            return;
        }
        log("listening on " + path_);
    }

    // Never blocks SteamVR's frame: whatever has arrived, line by line.
    void read_commands() {
        if (listener_ < 0) {
            return;
        }
        for (;;) {
            const int fd = ::accept4(listener_, nullptr, nullptr, SOCK_NONBLOCK | SOCK_CLOEXEC);
            if (fd < 0) {
                break;
            }
            ucred peer{};
            socklen_t size = sizeof peer;
            if (::getsockopt(fd, SOL_SOCKET, SO_PEERCRED, &peer, &size) != 0 || peer.uid != ::getuid() ||
                clients_.size() >= 4) {
                ::close(fd);
                continue;
            }
            clients_.push_back(fd);
            buffers_.emplace_back();
        }
        for (std::size_t i = 0; i < clients_.size();) {
            char data[512];
            const auto got = ::recv(clients_[i], data, sizeof data, 0);
            if (got > 0) {
                auto& buffer = buffers_[i];
                buffer.append(data, static_cast<std::size_t>(got));
                for (auto end = buffer.find('\n'); end != std::string::npos; end = buffer.find('\n')) {
                    controller_.command(buffer.substr(0, end));
                    buffer.erase(0, end + 1);
                }
                if (buffer.size() > 4096) {
                    buffer.clear();
                }
                continue; // read more from the same client
            }
            if (got == 0 || (errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR)) {
                ::close(clients_[i]);
                clients_.erase(clients_.begin() + static_cast<long>(i));
                buffers_.erase(buffers_.begin() + static_cast<long>(i));
                continue;
            }
            ++i;
        }
    }

    LaserController controller_;
    std::string path_;
    int listener_ = -1;
    std::vector<int> clients_;
    std::vector<std::string> buffers_;
};

Provider provider;

} // namespace

extern "C" __attribute__((visibility("default"))) void* HmdDriverFactory(const char* interface, int* error) {
    if (std::strcmp(interface, vr::IServerTrackedDeviceProvider_Version) == 0) {
        return &provider;
    }
    if (error) {
        *error = vr::VRInitError_Init_InterfaceNotFound;
    }
    return nullptr;
}
