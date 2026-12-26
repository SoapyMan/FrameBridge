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
// It also owns FrameBridge's virtual keyboard and mouse (InputDevices), so
// they exist before vrcompositor starts and outlive agent reconnects.
//
// Control: line commands on a unix socket, $XDG_RUNTIME_DIR/framebridge-laser.sock
// (0600, the user's own), read on a thread of its own:
//   hello              answers "framebridge-driver 1 [keyboard] [mouse]"
//   key <evdev> 0|1    the keyboard
//   mbutton <evdev> 0|1, mmove <dx> <dy>, mwheel <v> <h>   the system pointer
// The rest drive the laser, on SteamVR's next frame:
//   show 0|1           the controller is connected and tracked, or not
//   center             points where the head looks now
//   aim <yaw> <pitch>  degrees from straight ahead (yaw left +, pitch up +)
//   move <dyaw> <dpitch>
//   trigger 0|1        left click
//   right 0|1          right click
//   middle 0|1         middle click
//   system 0|1         the system button: shows and hides the dashboard
//   take               takes the dashboard's pointer (a press bound only to
//                      switchlaserhand, so it never clicks)
//   scroll <notches>   positive up; the joystick is deflected per notch
//   nudge              connects HelperHand for a moment (see there)
// Keys pass through to the keyboard and are never logged; a failure leaves
// SteamVR running without this controller or these devices.
#include <openvr_driver.h>

#include "uinput_mouse.hpp"
#include "uinput_sink.hpp"

#include <algorithm>
#include <atomic>
#include <chrono>
#include <memory>
#include <mutex>
#include <poll.h>
#include <set>
#include <thread>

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
        input->CreateBooleanComponent(container, "/input/system/click", &system_);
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
        // A press in the frame that shows the controller would reach
        // SteamVR before the controller does: it waits for the next frame.
        if (shown_ && !connected_ && std::sscanf(line.c_str(), "%*s %d", &flag) == 1 &&
            line.rfind("show", 0) != 0) {
            deferred_.push_back(line);
            return;
        }
        if (std::sscanf(line.c_str(), "show %d", &flag) == 1) {
            shown_ = flag != 0;
            if (!shown_) {
                release_buttons();
                connected_ = false;
                deferred_.clear();
            }
        } else if (line == "center") {
            yaw0_ = head_yaw_;
            yaw_ = 0;
            pitch_ = head_pitch_;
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
        } else if (std::sscanf(line.c_str(), "system %d", &flag) == 1) {
            set(system_, flag != 0);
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
        if (shown_ && !connected_) {
            connected_ = true;
            auto lines = std::move(deferred_);
            deferred_.clear();
            for (const auto& line : lines) {
                command(line);
            }
        }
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
        for (const auto component : {trigger_, right_, middle_, take_, system_}) {
            input->UpdateBooleanComponent(component, false, 0);
        }
        input->UpdateScalarComponent(trigger_value_, 0.0f, 0);
        input->UpdateScalarComponent(stick_x_, 0.0f, 0);
        input->UpdateScalarComponent(stick_y_, 0.0f, 0);
        take_frames_ = scroll_ = scroll_phase_ = 0;
    }

    uint32_t id_ = vr::k_unTrackedDeviceIndexInvalid;
    vr::VRInputComponentHandle_t trigger_{}, trigger_value_{}, right_{}, middle_{}, take_{}, system_{}, stick_x_{},
        stick_y_{};
    vr::DriverPose_t pose_{};
    bool shown_{}, centered_{};
    bool connected_{}; // SteamVR has had a frame with the controller connected
    std::vector<std::string> deferred_;
    int take_frames_{}, scroll_{}, scroll_phase_{}, scroll_dir_{};
    double head_yaw_{}, head_pitch_{}, yaw0_{}, yaw_{}, pitch_{};
    double press_yaw_{}, press_pitch_{}; // the head at the trigger's press
};

// A right hand that is there for a moment only. When the dashboard closes in
// the middle of a drag with the laser (Steam closes it by itself when a game's
// window opens), SteamVR forgets the pointer and gives it to the laser no more:
// not for "take", a press or a reconnect. A hand controller that connects frees
// it, and the laser has it a moment later; the helper itself has no buttons,
// as asking for the pointer would take it from the laser again. Added on the first
// need, so that SteamVR normally never hears of this device.
class HelperHand : public vr::ITrackedDeviceServerDriver {
  public:
    vr::EVRInitError Activate(uint32_t id) override {
        id_ = id;
        auto* properties = vr::VRProperties();
        const auto container = properties->TrackedDeviceToPropertyContainer(id);
        properties->SetStringProperty(container, vr::Prop_ModelNumber_String, "FrameBridge helper");
        properties->SetStringProperty(container, vr::Prop_ManufacturerName_String, "FrameBridge");
        properties->SetStringProperty(container, vr::Prop_TrackingSystemName_String, "framebridge");
        properties->SetStringProperty(container, vr::Prop_SerialNumber_String, serial);
        properties->SetStringProperty(container, vr::Prop_ControllerType_String, "framebridge_hand");
        properties->SetStringProperty(container, vr::Prop_InputProfilePath_String,
                                      "{framebridge}/input/framebridge_hand_profile.json");
        properties->SetStringProperty(container, vr::Prop_RenderModelName_String,
                                      "{framebridge}/rendermodels/framebridge_laser_invisible");
        properties->SetInt32Property(container, vr::Prop_ControllerRoleHint_Int32,
                                     vr::TrackedControllerRole_RightHand);
        properties->SetInt32Property(container, vr::Prop_DeviceClass_Int32, vr::TrackedDeviceClass_Controller);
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

    void nudge() {
        if (!added_) {
            added_ = vr::VRServerDriverHost()->TrackedDeviceAdded(serial, vr::TrackedDeviceClass_Controller, this);
        }
        since_ = Clock::now();
        connected_ = added_;
        log(added_ ? "helper hand connects" : "helper hand not added");
    }

    // `pose` is the laser's: the helper points where the laser does.
    void run_frame(vr::DriverPose_t pose) {
        if (!connected_ || id_ == vr::k_unTrackedDeviceIndexInvalid) {
            return;
        }
        connected_ = Clock::now() - since_ < std::chrono::seconds(2);
        pose.deviceIsConnected = connected_;
        pose.poseIsValid = pose.poseIsValid && connected_;
        pose.result = pose.poseIsValid ? vr::TrackingResult_Running_OK : vr::TrackingResult_Running_OutOfRange;
        pose_ = pose;
        vr::VRServerDriverHost()->TrackedDevicePoseUpdated(id_, pose_, sizeof pose_);
    }

  private:
    using Clock = std::chrono::steady_clock;
    static constexpr const char* serial = "framebridge-hand";
    uint32_t id_ = vr::k_unTrackedDeviceIndexInvalid;
    vr::DriverPose_t pose_{};
    Clock::time_point since_{};
    bool added_{}, connected_{};
};

// Keys and the system pointer for whichever agent is connected. The devices
// are made once, when SteamVR loads this driver: vrcompositor opens input
// devices only when it starts (after the drivers), so devices made later by
// an agent stay unseen, and a reconnecting agent would lose its keyboard.
// What each connection holds is released when it goes.
class InputDevices {
  public:
    InputDevices() {
        try {
            keyboard_ = std::make_unique<framebridge::UInputSink>();
        } catch (const std::exception& error) {
            log(std::string("no keyboard: ") + error.what());
        }
        try {
            mouse_ = std::make_unique<framebridge::UInputMouse>();
        } catch (const std::exception& error) {
            log(std::string("no mouse: ") + error.what());
        }
    }

    // "keyboard mouse", or whichever of them exists.
    std::string names() const {
        std::string text = keyboard_ ? "keyboard" : "";
        if (mouse_) {
            text += text.empty() ? "mouse" : " mouse";
        }
        return text;
    }

    struct Held {
        std::set<std::uint16_t> keys, buttons;
    };

    // True when the line was an input command (handled here, at once).
    bool command(const std::string& line, Held& held) {
        unsigned code = 0;
        int value = 0, x = 0, y = 0;
        if (std::sscanf(line.c_str(), "key %u %d", &code, &value) == 2) {
            if (keyboard_ && keyboard_->key(static_cast<std::uint16_t>(code), value != 0)) {
                value ? (void)held.keys.insert(code) : (void)held.keys.erase(code);
            }
        } else if (std::sscanf(line.c_str(), "mbutton %u %d", &code, &value) == 2) {
            if (mouse_ && mouse_->button(static_cast<std::uint16_t>(code), value != 0)) {
                value ? (void)held.buttons.insert(code) : (void)held.buttons.erase(code);
            }
        } else if (std::sscanf(line.c_str(), "mmove %d %d", &x, &y) == 2) {
            if (mouse_) {
                mouse_->move(x, y);
            }
        } else if (std::sscanf(line.c_str(), "mwheel %d %d", &x, &y) == 2) {
            if (mouse_) {
                mouse_->wheel(x, y);
            }
        } else {
            return false;
        }
        return true;
    }

    void release(Held& held) {
        for (const auto code : held.keys) {
            keyboard_->key(code, false);
        }
        for (const auto code : held.buttons) {
            mouse_->button(code, false);
        }
        held = {};
    }

  private:
    std::unique_ptr<framebridge::UInputSink> keyboard_;
    std::unique_ptr<framebridge::UInputMouse> mouse_;
};

class Provider : public vr::IServerTrackedDeviceProvider {
  public:
    vr::EVRInitError Init(vr::IVRDriverContext* context) override {
        VR_INIT_SERVER_DRIVER_CONTEXT(context);
        devices_ = std::make_unique<InputDevices>();
        log("input devices: " + devices_->names());
        if (open_socket()) {
            running_ = true;
            reader_ = std::thread([this] { serve(); });
        }
        if (!vr::VRServerDriverHost()->TrackedDeviceAdded("framebridge-laser", vr::TrackedDeviceClass_Controller,
                                                         &controller_)) {
            log("controller not added");
        }
        return vr::VRInitError_None;
    }
    // The reader stops first, releasing what its connections hold; then the
    // devices go, then the socket's name.
    void Cleanup() override {
        running_ = false;
        if (reader_.joinable()) {
            reader_.join();
        }
        devices_.reset();
        if (listener_ >= 0) {
            ::close(listener_);
            ::unlink(path_.c_str());
        }
        listener_ = -1;
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
    }
    const char* const* GetInterfaceVersions() override { return vr::k_InterfaceVersions; }
    void RunFrame() override {
        std::vector<std::string> lines;
        {
            std::lock_guard lock(laser_mutex_);
            lines.swap(laser_lines_);
        }
        for (const auto& line : lines) {
            if (line == "nudge") {
                helper_.nudge();
            } else {
                controller_.command(line);
            }
        }
        controller_.run_frame();
        helper_.run_frame(controller_.GetPose());
        vr::VREvent_t event{};
        while (vr::VRServerDriverHost()->PollNextEvent(&event, sizeof event)) {
        }
    }
    bool ShouldBlockStandbyMode() override { return false; }
    void EnterStandby() override {}
    void LeaveStandby() override {}

  private:
    struct Client {
        int fd;
        std::string buffer;
        InputDevices::Held held;
        bool shows = false; // wants the laser
    };

    bool open_socket() {
        path_ = socket_path();
        sockaddr_un address{};
        address.sun_family = AF_UNIX;
        if (path_.size() >= sizeof address.sun_path) {
            log("socket path too long");
            return false;
        }
        std::memcpy(address.sun_path, path_.c_str(), path_.size() + 1);
        listener_ = ::socket(AF_UNIX, SOCK_STREAM | SOCK_NONBLOCK | SOCK_CLOEXEC, 0);
        if (listener_ < 0) {
            log("no socket");
            return false;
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
            return false;
        }
        log("listening on " + path_);
        return true;
    }

    // The socket's own thread: input commands go to the devices at once,
    // laser commands wait for SteamVR's next frame. Typed keys are never
    // logged.
    void serve() {
        std::vector<Client> clients;
        while (running_) {
            std::vector<pollfd> fds{{listener_, POLLIN, 0}};
            for (const auto& client : clients) {
                fds.push_back({client.fd, POLLIN, 0});
            }
            if (::poll(fds.data(), fds.size(), 100) <= 0) {
                continue;
            }
            if (fds[0].revents & POLLIN) {
                accept_clients(clients);
            }
            for (std::size_t i = 0; i < clients.size();) {
                const bool ready = i + 1 < fds.size() && fds[i + 1].fd == clients[i].fd && fds[i + 1].revents != 0;
                if (ready && !read_client(clients[i], clients)) {
                    devices_->release(clients[i].held);
                    ::close(clients[i].fd);
                    const bool showed = clients[i].shows;
                    clients.erase(clients.begin() + static_cast<long>(i));
                    if (showed) {
                        hide_unwanted(clients);
                    }
                    fds.erase(fds.begin() + static_cast<long>(i) + 1);
                    continue;
                }
                ++i;
            }
        }
        for (auto& client : clients) {
            devices_->release(client.held);
            ::close(client.fd);
        }
    }

    void accept_clients(std::vector<Client>& clients) {
        for (;;) {
            const int fd = ::accept4(listener_, nullptr, nullptr, SOCK_CLOEXEC);
            if (fd < 0) {
                return;
            }
            ucred peer{};
            socklen_t size = sizeof peer;
            if (::getsockopt(fd, SOL_SOCKET, SO_PEERCRED, &peer, &size) != 0 || peer.uid != ::getuid() ||
                clients.size() >= 8) {
                ::close(fd);
                continue;
            }
            clients.push_back({fd, {}, {}, false});
        }
    }

    void laser(const std::string& line) {
        std::lock_guard lock(laser_mutex_);
        laser_lines_.push_back(line);
    }

    // Each PC has an agent of its own; the laser goes with the last that wants it.
    void hide_unwanted(const std::vector<Client>& clients) {
        if (std::none_of(clients.begin(), clients.end(), [](const Client& client) { return client.shows; })) {
            laser("show 0");
        }
    }

    // False when the client is gone.
    bool read_client(Client& client, const std::vector<Client>& clients) {
        char data[1024];
        const auto got = ::recv(client.fd, data, sizeof data, MSG_DONTWAIT);
        if (got == 0 || (got < 0 && errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR)) {
            return false;
        }
        if (got < 0) {
            return true;
        }
        client.buffer.append(data, static_cast<std::size_t>(got));
        for (auto end = client.buffer.find('\n'); end != std::string::npos; end = client.buffer.find('\n')) {
            const std::string line = client.buffer.substr(0, end);
            client.buffer.erase(0, end + 1);
            if (line == "hello") {
                const std::string reply = "framebridge-driver 1 " + devices_->names() + "\n";
                ::send(client.fd, reply.data(), reply.size(), MSG_NOSIGNAL | MSG_DONTWAIT);
            } else if (devices_->command(line, client.held)) {
                continue;
            } else if (line == "show 0") {
                client.shows = false;
                hide_unwanted(clients);
            } else if (line == "show 1" || client.shows) {
                client.shows = true;
                laser(line);
            } // else from an agent without the laser: it may be another's now
        }
        if (client.buffer.size() > 4096) {
            client.buffer.clear();
        }
        return true;
    }

    LaserController controller_;
    HelperHand helper_;
    std::unique_ptr<InputDevices> devices_;
    std::string path_;
    int listener_ = -1;
    std::atomic<bool> running_{false};
    std::thread reader_;
    std::mutex laser_mutex_;
    std::vector<std::string> laser_lines_;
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
