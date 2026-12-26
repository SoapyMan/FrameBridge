#include "session.hpp"

#include "framebridge_protocol.h"
#include "version.hpp"

#include <algorithm>
#include <cerrno>
#include <chrono>
#include <cstdlib>
#include <iostream>
#include <poll.h>
#include <sstream>
#include <unistd.h>
#include <vector>

namespace framebridge {
namespace {

using Clock = std::chrono::steady_clock;

double seconds_since(Clock::time_point then) {
    return std::chrono::duration<double>(Clock::now() - then).count();
}

const char* mode_name(ClipboardMode mode) {
    switch (mode) {
    case ClipboardMode::ToFrame:
        return "to-frame";
    case ClipboardMode::ToPc:
        return "to-pc";
    case ClipboardMode::Both:
        return "both";
    default:
        return "off";
    }
}

} // namespace

Session::Session(int in, int out, KeySink& keys, Clipboard* clipboard, MouseFactory mouse,
                 VrKeyboard* keyboard)
    : in_(in), out_(out), keys_(keys), clipboard_(clipboard), make_mouse_(std::move(mouse)),
      keyboard_(keyboard) {}

bool Session::send_panel(const VrKeyboard::State& state) {
    // PANEL (docs/protocol.md): shown, target, typing, language. The
    // target comes from the overlay the keyboard opened for: Steam's
    // streaming client, Steam's own interface, or anything else on the
    // Frame. Keys still go to uinput; the PC only takes its keyboard.
    std::uint8_t target = 0;
    if (state.open) {
        if (state.overlay.rfind("steamlink", 0) == 0) {
            target = 3;
        } else if (state.overlay.rfind("valve.steam.gamepadui", 0) == 0) {
            target = 2;
        } else {
            target = 1;
        }
    }
    const char payload[3] = {static_cast<char>(state.open ? 1 : 0), static_cast<char>(target),
                             static_cast<char>(state.open ? 1 : 0)};
    return send(FBR_PANEL, payload, sizeof payload);
}

MouseSink* Session::mouse() {
    if (!mouse_ && make_mouse_ && !mouse_failed_) {
        try {
            mouse_ = make_mouse_(mouse_laser_);
            std::cerr << "framebridge-agent: mouse goes to " << mouse_->name() << '\n';
            status(0, "mouse: " + mouse_->name());
        } catch (const std::exception& error) {
            mouse_failed_ = true; // said once; mouse frames are then dropped
            std::cerr << "framebridge-agent: no mouse: " << error.what() << '\n';
            status(2, std::string("no mouse: ") + error.what());
        }
    }
    return mouse_.get();
}

void Session::release_all() {
    keys_.release_all();
    console_.release_all();
    if (mouse_) {
        mouse_->release_all();
    }
}

// Motion that arrived together, as it does after a hitch in the network, is
// one step: each on its own would overflow a reader's event queue and get lost.
void Session::move_mouse() {
    if (moved_x_ == 0 && moved_y_ == 0) {
        return;
    }
    if (auto* pointer = mouse()) {
        pointer->move(moved_x_, moved_y_);
    }
    moved_x_ = moved_y_ = 0;
}

bool Session::write_all(const void* data, std::size_t size) {
    const auto* bytes = static_cast<const char*>(data);
    while (size > 0) {
        const auto written = ::write(out_, bytes, size);
        if (written < 0) {
            if (errno == EINTR) {
                continue;
            }
            return false;
        }
        bytes += written;
        size -= static_cast<std::size_t>(written);
    }
    return true;
}

bool Session::send(unsigned type, const void* payload, std::uint32_t length) {
    unsigned char header[FBR_HEADER_SIZE];
    fbr_header(header, static_cast<std::uint8_t>(type), length);
    return write_all(header, sizeof header) && (length == 0 || write_all(payload, length));
}

bool Session::send_picture_part() {
    constexpr std::size_t part_size = 64 * 1024;
    const auto size = std::min(part_size, picture_.size() - picture_sent_);
    std::string part(8, '\0');
    fbr_put_u32(reinterpret_cast<std::uint8_t*>(part.data()), static_cast<std::uint32_t>(picture_.size()));
    fbr_put_u32(reinterpret_cast<std::uint8_t*>(part.data()) + 4, static_cast<std::uint32_t>(picture_sent_));
    part.append(picture_, picture_sent_, size);
    picture_sent_ += size;
    if (picture_sent_ == picture_.size()) {
        picture_.clear();
        picture_.shrink_to_fit();
        picture_sent_ = 0;
    }
    return send(FBR_PICTURE, part.data(), static_cast<std::uint32_t>(part.size()));
}

// BATTERY, if it changed since the PC last heard. False when the link failed.
bool Session::send_battery_change() {
    const auto now = read_battery();
    if (!now || now == battery_) {
        return true;
    }
    battery_ = now;
    const char payload[] = {static_cast<char>(now->percent), static_cast<char>(now->state),
                            static_cast<char>(now->plugged)};
    return send(FBR_BATTERY, payload, sizeof payload);
}

bool Session::status(int level, const std::string& text) {
    std::string payload(1, static_cast<char>(level));
    payload += text;
    return send(FBR_STATUS, payload.data(), static_cast<std::uint32_t>(payload.size()));
}

// The client speaks first: one line, "FRAMEBRIDGE 2". Read byte by byte so no
// frame bytes that follow it are consumed here.
bool Session::handshake() {
    std::string line;
    const auto started = Clock::now();
    while (line.size() < FBR_MAX_LINE) {
        pollfd descriptor{in_, POLLIN, 0};
        const int remaining = static_cast<int>(10000 - seconds_since(started) * 1000);
        if (remaining <= 0 || ::poll(&descriptor, 1, remaining) <= 0) {
            return false;
        }
        char c{};
        if (::read(in_, &c, 1) != 1) {
            return false;
        }
        line += c;
        if (c == '\n') {
            break;
        }
    }
    if (line != FBR_HELLO) {
        write_all("ERR version\n", 12);
        return false;
    }
    std::ostringstream reply;
    reply << "OK " << FBR_VERSION << " framebridge-agent " << agent_version << " keys=" << keys_.name()
          << " clipboard=" << (clipboard_ ? "x11" : "off") << '\n';
    const auto text = reply.str();
    return write_all(text.data(), text.size());
}

void Session::apply_settings(const std::string& lines) {
    std::istringstream stream(lines);
    std::string line;
    while (std::getline(stream, line)) {
        const auto equals = line.find('=');
        if (equals == std::string::npos) {
            continue;
        }
        const auto key = line.substr(0, equals);
        const auto value = line.substr(equals + 1);
        if (key == "clipboard") {
            mode_ = value == "to-frame" ? ClipboardMode::ToFrame
                    : value == "to-pc"  ? ClipboardMode::ToPc
                    : value == "both"   ? ClipboardMode::Both
                                        : ClipboardMode::Off;
            if (clipboard_) {
                clipboard_->set_watch(mode_ == ClipboardMode::ToPc || mode_ == ClipboardMode::Both);
            }
            std::cerr << "framebridge-agent: clipboard " << mode_name(mode_) << '\n';
        } else if (key == "mouse") {
            // A new choice takes effect with the next mouse frame: the old
            // sink lets go of its buttons and goes (the laser hides).
            const bool laser = value != "pointer";
            if (laser != mouse_laser_) {
                mouse_laser_ = laser;
                mouse_.reset();
                mouse_failed_ = false;
                if (mouse_captured_) {
                    if (auto* pointer = mouse()) {
                        pointer->wake();
                    }
                }
            }
            std::cerr << "framebridge-agent: mouse in VR " << (laser ? "on" : "off") << '\n';
        } else if (key == "claim") {
            // A capture starts: "now", or "if-free" when nobody asked for it here.
            taken_ = !claim_.take(value == "if-free");
            if (taken_) {
                status(0, "capture: taken");
            }
        } else if (key == "captured") {
            captured_ = value == "1" && !taken_;
            if (value != "1") {
                claim_.drop();
                taken_ = false;
            }
        } else if (key == "mouse_captured") {
            mouse_captured_ = value == "1" && !taken_;
            if (mouse_captured_) {
                if (auto* pointer = mouse()) {
                    pointer->wake();
                }
            }
        } else if (key == "battery_notify" || key == "battery_low" || key == "sleep_minutes") {
            auto kept = battery_store_.settings();
            if (key == "battery_notify") {
                kept.notify = value == "1";
            } else if (key == "battery_low") {
                kept.low_percent = std::atoi(value.c_str());
            } else {
                kept.sleep_minutes = std::atoi(value.c_str());
            }
            battery_store_.save(kept);
        } else if (key == "layout") {
            // Keys held now were typed in the old layout; they come up
            // there too, as only their key codes travel.
            if (taken_) {
                continue; // the other PC's stays
            }
            if (value.empty()) {
                layout_.restore(); // the Frame's own layout, as before the PC's
            } else if (!layout_.set(value)) {
                status(1, "unknown layout");
            }
        }
    }
}

bool Session::dispatch(unsigned type, const unsigned char* payload, std::uint32_t length) {
    if (taken_ && (type == FBR_KEY || type == FBR_MOUSE_MOVE || type == FBR_MOUSE_WHEEL || type == FBR_MOUSE_BUTTON ||
                   (type == FBR_BANNER && length > 0))) { // it says that this PC captures
        return true;
    }
    switch (type) {
    case FBR_KEY:
        if (length >= 3) {
            const auto code = fbr_get_u16(payload);
            if (!console_.drops(code, payload[2] != 0)) {
                keys_.key(code, payload[2] != 0);
            }
        }
        return true;
    case FBR_RELEASE_ALL:
        release_all();
        mouse_captured_ = false; // a capture that starts says so next
        return true;
    case FBR_MOUSE_MOVE:
        centre_until_ = 0; // the user aims now
        if (length >= 4) {
            moved_x_ += static_cast<std::int16_t>(fbr_get_u16(payload));
            moved_y_ += static_cast<std::int16_t>(fbr_get_u16(payload + 2));
        }
        return true;
    case FBR_MOUSE_WHEEL:
        centre_until_ = 0;
        if (length >= 4) {
            if (auto* pointer = mouse()) {
                pointer->wheel(static_cast<std::int16_t>(fbr_get_u16(payload)),
                               static_cast<std::int16_t>(fbr_get_u16(payload + 2)));
            }
        }
        return true;
    case FBR_MOUSE_BUTTON:
        centre_until_ = 0;
        if (length >= 3) {
            if (auto* pointer = mouse()) {
                pointer->button(fbr_get_u16(payload), payload[2] != 0);
            }
        }
        return true;
    case FBR_CLIPBOARD:
        if (length >= 8 && clipboard_ &&
            (mode_ == ClipboardMode::ToFrame || mode_ == ClipboardMode::Both)) {
            clipboard_->set(std::string(reinterpret_cast<const char*>(payload) + 8, length - 8));
        }
        return true;
    case FBR_BANNER:
        if (keyboard_) {
            const int width = length >= 4 ? fbr_get_u16(payload) : 0;
            const int height = length >= 4 ? fbr_get_u16(payload + 2) : 0;
            if (width > 0 && height > 0 && length == 4 + std::uint64_t{4} * width * height) {
                keyboard_->set_banner(width, height, std::vector<unsigned char>(payload + 4, payload + length));
            } else {
                keyboard_->set_banner(0, 0, {}); // empty, or not a picture: hidden
            }
        }
        return true;
    case FBR_BATTERY_BANNER:
        if (length > 1) {
            battery_store_.save_picture(payload[0], payload + 1, length - 1);
        }
        return true;
    case FBR_SLEEP:
        // The watcher does it: logind refuses a session over SSH.
        if (std::system("systemctl --user kill --signal=USR1 --kill-whom=main framebridge-battery.service "
                        ">/dev/null 2>&1") != 0) {
            status(2, "can't sleep: framebridge-battery isn't running");
        }
        return true;
    case FBR_SCREENSHOT:
        if (!keyboard_) {
            const unsigned char none[8]{};
            send(FBR_PICTURE, none, sizeof none);
        } else if (picture_.empty()) {
            keyboard_->request_screenshot(length < 1 || payload[0] != 0);
        }
        return true;
    case FBR_SETTINGS:
        apply_settings(std::string(reinterpret_cast<const char*>(payload), length));
        return true;
    default:
        return true; // heartbeats and unknown types: only proof of life
    }
}

int Session::run() {
    if (!handshake()) {
        std::cerr << "framebridge-agent: no valid handshake\n";
        return 2;
    }
    std::cerr << "framebridge-agent: connected, keys go to " << keys_.name() << '\n';
    status(0, "keys: " + keys_.name() + "; clipboard: " +
                  (clipboard_ ? clipboard_->describe() : std::string("off")));

    std::vector<unsigned char> payload(FBR_MAX_PAYLOAD);
    fbr_decoder decoder{};
    fbr_decoder_init(&decoder, payload.data());
    std::vector<unsigned char> buffer(64 * 1024);
    auto last_received = Clock::now();
    auto last_sent = Clock::now();
    auto last_maintain = Clock::now();
    auto last_upkeep = Clock::now();
    auto last_console = Clock::time_point{};
    constexpr double abandoned_after_seconds = 30;
    constexpr double battery_every_seconds = 5;
    auto last_battery = Clock::now();
    if (!send_battery_change()) {
        return 1;
    }
    bool quiet = false; // keys were released for silence; nothing more to do until data arrives
    std::string described = clipboard_ ? clipboard_->describe() : "";
    const auto started = Clock::now();
    if (keyboard_) {
        keyboard_->poll(0);
        if (keyboard_->state().open && !send_panel(keyboard_->state())) {
            release_all();
            return 1;
        }
    }

    for (;;) {
        std::vector<pollfd> descriptors{{in_, POLLIN, 0}};
        if (clipboard_) {
            for (const int fd : clipboard_->fds()) {
                descriptors.push_back({fd, POLLIN, 0});
            }
        }
        const int ready = ::poll(descriptors.data(), descriptors.size(),
                                 !picture_.empty()                           ? 0
                                 : keyboard_ && keyboard_->screenshot_busy() ? 20
                                 : captured_ ? FBR_CAPTURE_HEARTBEAT_MS
                                             : 100);
        if (ready < 0 && errno != EINTR) {
            release_all();
            return 1;
        }
        if (descriptors[0].revents & (POLLIN | POLLHUP | POLLERR)) {
            const auto got = ::read(in_, buffer.data(), buffer.size());
            if (got == 0) {
                release_all();
                std::cerr << "framebridge-agent: peer closed\n";
                return 0;
            }
            if (got < 0 && errno != EINTR && errno != EAGAIN) {
                release_all();
                return 1;
            }
            if (got > 0) {
                last_received = Clock::now();
                quiet = false;
                std::size_t at = 0;
                while (at < static_cast<std::size_t>(got)) {
                    std::size_t used = 0;
                    std::uint8_t type = 0;
                    const std::uint8_t* frame = nullptr;
                    std::uint32_t length = 0;
                    const auto result = fbr_decode(&decoder, buffer.data() + at,
                                                   static_cast<std::size_t>(got) - at, &used, &type,
                                                   &frame, &length);
                    at += used;
                    if (result == FBR_ERROR) {
                        release_all();
                        status(2, "oversized frame");
                        return 1;
                    }
                    if (result == FBR_FRAME) {
                        if (type != FBR_MOUSE_MOVE) {
                            move_mouse(); // a click lands where the motion before it led
                        }
                        dispatch(type, frame, length);
                    }
                }
                move_mouse();
            }
        }
        // A mouse sends up to 1000 frames a second, and the rest of this pass
        // (SteamVR, X) takes about as long as the next one needs to arrive.
        constexpr double upkeep_every_seconds = 0.01;
        if (ready == 1 && descriptors[0].revents != 0 && picture_.empty() &&
            seconds_since(last_upkeep) < upkeep_every_seconds) {
            continue;
        }
        last_upkeep = Clock::now();
        if (claim_.lost()) {
            claim_.drop();
            taken_ = true;
            captured_ = mouse_captured_ = false;
            release_all();
            layout_.leave();
            std::cerr << "framebridge-agent: another PC captures\n";
            status(0, "capture: taken");
        }
        layout_.maintain();
        if (keyboard_) {
            if (const auto change = keyboard_->poll(seconds_since(started))) {
                std::cerr << "framebridge-agent: SteamVR keyboard " << (change->open ? "open" : "closed")
                          << '\n';
                if (!send_panel(*change)) {
                    release_all();
                    return 1;
                }
                last_sent = Clock::now();
            }
            if (const auto worn = keyboard_->take_worn_change()) {
                // HEADSET: the PC lets its keyboard and mouse go when it
                // comes off, and may take them when it goes on.
                constexpr double settling_seconds = 2;
                centre_until_ = *worn ? seconds_since(started) + settling_seconds : 0;
                const bool controllers = keyboard_->controllers_on();
                std::cerr << "framebridge-agent: headset " << (*worn ? "on" : "off") << ", controllers "
                          << (controllers ? "on" : "off") << '\n';
                const char payload[] = {static_cast<char>(*worn), static_cast<char>(controllers)};
                if (!send(FBR_HEADSET, payload, sizeof payload)) {
                    release_all();
                    return 1;
                }
                last_sent = Clock::now();
            }
        }
        if (seconds_since(last_battery) > battery_every_seconds) {
            last_battery = Clock::now();
            if (!send_battery_change()) {
                release_all();
                return 1;
            }
        }
        if (mouse_captured_ && !quiet && seconds_since(started) < centre_until_) {
            if (auto* pointer = mouse()) {
                pointer->wake();
            }
        }
        if (keyboard_) {
            if (auto png = keyboard_->take_screenshot(seconds_since(started))) {
                std::cerr << "framebridge-agent: screenshot, " << png->size() << " bytes\n";
                picture_ = std::move(*png);
                picture_sent_ = 0;
                if (picture_.empty() && !send_picture_part()) { // size 0: there is none
                    release_all();
                    return 1;
                }
            }
        }
        if (!picture_.empty()) {
            if (!send_picture_part()) {
                release_all();
                return 1;
            }
            last_sent = Clock::now();
        }
        if (clipboard_) {
            clipboard_->process();
            if (auto text = clipboard_->take_change();
                text && (mode_ == ClipboardMode::ToPc || mode_ == ClipboardMode::Both)) {
                std::string frame(8, '\0');
                fbr_put_u64(reinterpret_cast<std::uint8_t*>(frame.data()), ++clipboard_seq_);
                frame += *text;
                if (!send(FBR_CLIPBOARD, frame.data(), static_cast<std::uint32_t>(frame.size()))) {
                    release_all();
                    return 1;
                }
                last_sent = Clock::now();
            }
            if (seconds_since(last_maintain) > 2) {
                clipboard_->maintain();
                last_maintain = Clock::now();
                if (const auto now = clipboard_->describe(); now != described) {
                    described = now;
                    status(0, "clipboard: " + now);
                }
            }
        }
        if (seconds_since(last_console) > 1) {
            last_console = Clock::now();
            if (const int away = console_.away(); away != console_away_) {
                console_away_ = away;
                std::cerr << "framebridge-agent: " << (away ? "another console is shown\n" : "the console is back\n");
                status(away ? 2 : 0, away ? "console: away " + std::to_string(away) : "console: back");
            }
        }
        if (!quiet && seconds_since(last_received) * 1000 > FBR_TIMEOUT_MS) {
            release_all(); // the PC went quiet: nothing may stay held
            quiet = true;
            std::cerr << "framebridge-agent: peer silent, keys released\n";
        }
        // A PC that stays silent this long has already reconnected through
        // a new session (it gives up after FBR_TIMEOUT_MS). This one is a
        // leftover of a dead connection that sshd has not noticed, so it
        // goes away instead of holding its devices until TCP times out.
        if (seconds_since(last_received) > abandoned_after_seconds) {
            release_all();
            std::cerr << "framebridge-agent: peer gone, exiting\n";
            return 0;
        }
        if (seconds_since(last_sent) * 1000 >= (captured_ && !quiet ? FBR_CAPTURE_HEARTBEAT_MS : FBR_HEARTBEAT_MS)) {
            if (!send(FBR_HEARTBEAT, nullptr, 0)) {
                release_all();
                return 1;
            }
            last_sent = Clock::now();
        }
    }
}

} // namespace framebridge
