// FrameBridge's SteamVR driver: one controller whose ray starts below the
// wearer's head and points where it is told, so SteamVR draws its own laser
// and the dashboard and overlays take its buttons as mouse clicks.
//
// The controller is a treadmill, not a hand: the real controllers keep both
// hands, and its own input profile binds /user/treadmill to the dashboard's
// laser mouse (resources/input). SteamVR gives the treadmill path only when a
// device is added, so the role is set in Activate and never changes. The same
// idea as Frametop's ft_pointer (github.com/Frametop/frametop, MIT); this code
// is FrameBridge's own.
//
// Control: line commands on a unix socket, $XDG_RUNTIME_DIR/framebridge-laser.sock
// (0600, the user's own), read on SteamVR's frame thread without blocking:
//   show 0|1           the controller is connected and tracked, or not
//   center             straight ahead is where the head looks now
//   aim <yaw> <pitch>  degrees from straight ahead (yaw left +, pitch up +)
//   move <dyaw> <dpitch>
//   trigger 0|1        left click
//   right 0|1          right click
//   middle 0|1         middle click
//   take               takes the dashboard's pointer (a press bound only to
//                      switchlaserhand, so it never clicks)
//   scroll <notches>   positive up; the joystick is deflected per notch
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
        auto* properties = vr::VRProperties();
        const auto container = properties->TrackedDeviceToPropertyContainer(id);
        properties->SetStringProperty(container, vr::Prop_ModelNumber_String, "FrameBridge mouse laser");
        properties->SetStringProperty(container, vr::Prop_ManufacturerName_String, "FrameBridge");
        properties->SetStringProperty(container, vr::Prop_TrackingSystemName_String, "framebridge");
        properties->SetStringProperty(container, vr::Prop_SerialNumber_String, "framebridge-laser");
        properties->SetStringProperty(container, vr::Prop_ControllerType_String, "framebridge_laser");
        properties->SetStringProperty(container, vr::Prop_InputProfilePath_String,
                                      "{framebridge}/input/framebridge_laser_profile.json");
        properties->SetStringProperty(container, vr::Prop_RenderModelName_String,
                                      "{framebridge}/rendermodels/framebridge_laser_invisible");
        properties->SetInt32Property(container, vr::Prop_ControllerRoleHint_Int32,
                                     vr::TrackedControllerRole_Treadmill);
        properties->SetInt32Property(container, vr::Prop_DeviceClass_Int32, vr::TrackedDeviceClass_Controller);
        auto* input = vr::VRDriverInput();
        input->CreateBooleanComponent(container, "/input/trigger/click", &trigger_);
        input->CreateScalarComponent(container, "/input/trigger/value", &trigger_value_,
                                     vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
        input->CreateBooleanComponent(container, "/input/b/click", &right_);
        input->CreateBooleanComponent(container, "/input/x/click", &middle_);
        input->CreateBooleanComponent(container, "/input/a/click", &take_);
        input->CreateScalarComponent(container, "/input/joystick/x", &stick_x_, vr::VRScalarType_Absolute,
                                     vr::VRScalarUnits_NormalizedTwoSided);
        input->CreateScalarComponent(container, "/input/joystick/y", &stick_y_, vr::VRScalarType_Absolute,
                                     vr::VRScalarUnits_NormalizedTwoSided);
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
        if (id_ == vr::k_unTrackedDeviceIndexInvalid) {
            return;
        }
        double a = 0, b = 0;
        int flag = 0;
        if (std::sscanf(line.c_str(), "show %d", &flag) == 1) {
            shown_ = flag != 0;
            if (!shown_) {
                release_buttons();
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
        } else if (std::sscanf(line.c_str(), "trigger %d", &flag) == 1) {
            follow_gaze_drag(flag != 0);
            set(trigger_, flag != 0);
            vr::VRDriverInput()->UpdateScalarComponent(trigger_value_, flag != 0 && shown_ ? 1.0f : 0.0f, 0);
        } else if (std::sscanf(line.c_str(), "right %d", &flag) == 1) {
            set(right_, flag != 0);
        } else if (std::sscanf(line.c_str(), "middle %d", &flag) == 1) {
            set(middle_, flag != 0);
        } else if (line == "take") {
            take_frames_ = shown_ ? 3 : 0; // held a few frames, so SteamVR sees the press
            set(take_, shown_);
        } else if (std::sscanf(line.c_str(), "scroll %d", &flag) == 1) {
            scroll_ += flag;
        }
        pitch_ = std::fmax(-1.4, std::fmin(1.4, pitch_));
    }

    void run_frame() {
        if (id_ == vr::k_unTrackedDeviceIndexInvalid) {
            return;
        }
        update_pose();
        if (take_frames_ > 0 && --take_frames_ == 0) {
            set(take_, false);
        }
        step_scroll();
    }

  private:
    void update_pose() {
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
            head_pitch_ = std::asin(std::fmax(-1.0, std::fmin(1.0, -m[1][2])));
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
    }

    // The dashboard moves what a treadmill drags by the wearer's gaze, not
    // by this laser. A press that ends with the head turned is such a drag:
    // the laser then points where the head looks, at what was dragged,
    // instead of where it was left.
    void follow_gaze_drag(bool down) {
        constexpr double turned = 8 * pi / 180;
        if (down) {
            press_yaw_ = head_yaw_;
            press_pitch_ = head_pitch_;
            return;
        }
        const double yaw = std::remainder(head_yaw_ - press_yaw_, 2 * pi);
        if (std::fabs(yaw) > turned || std::fabs(head_pitch_ - press_pitch_) > turned) {
            yaw0_ = head_yaw_;
            yaw_ = 0;
            pitch_ = head_pitch_;
            log("laser follows a gaze drag");
        }
    }

    // One notch: the joystick deflected for a few frames, then centred for
    // a few, which the dashboard's discrete scroll counts as one step.
    void step_scroll() {
        constexpr int deflected = 3, centred = 2;
        if (scroll_phase_ == 0 && scroll_ == 0) {
            return;
        }
        if (scroll_phase_ == 0) {
            scroll_dir_ = scroll_ > 0 ? 1 : -1;
            scroll_ -= scroll_dir_;
        }
        ++scroll_phase_;
        const bool pushed = scroll_phase_ <= deflected && shown_;
        vr::VRDriverInput()->UpdateScalarComponent(stick_y_, pushed ? static_cast<float>(scroll_dir_) : 0.0f, 0);
        if (scroll_phase_ >= deflected + centred) {
            scroll_phase_ = 0;
        }
    }

    void set(vr::VRInputComponentHandle_t component, bool down) {
        vr::VRDriverInput()->UpdateBooleanComponent(component, down && shown_, 0);
    }

    // Hidden, nothing stays pressed: every button and the stick go back.
    void release_buttons() {
        auto* input = vr::VRDriverInput();
        for (const auto component : {trigger_, right_, middle_, take_}) {
            input->UpdateBooleanComponent(component, false, 0);
        }
        input->UpdateScalarComponent(trigger_value_, 0.0f, 0);
        input->UpdateScalarComponent(stick_x_, 0.0f, 0);
        input->UpdateScalarComponent(stick_y_, 0.0f, 0);
        take_frames_ = scroll_ = scroll_phase_ = 0;
    }

    uint32_t id_ = vr::k_unTrackedDeviceIndexInvalid;
    vr::VRInputComponentHandle_t trigger_{}, trigger_value_{}, right_{}, middle_{}, take_{}, stick_x_{}, stick_y_{};
    vr::DriverPose_t pose_{};
    bool shown_{}, centered_{};
    int take_frames_{}, scroll_{}, scroll_phase_{}, scroll_dir_{};
    double head_yaw_{}, head_pitch_{}, yaw0_{}, yaw_{}, pitch_{};
    double press_yaw_{}, press_pitch_{}; // the head at the trigger's press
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
