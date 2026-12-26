#include "wayland_clipboard.hpp"

#include "ext-data-control-v1-client-protocol.h"

#include <algorithm>
#include <cerrno>
#include <chrono>
#include <csignal>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <iostream>
#include <poll.h>
#include <string_view>
#include <thread>
#include <unistd.h>
#include <utility>
#include <wayland-client.h>

namespace framebridge {

namespace {

using Clock = std::chrono::steady_clock;

// Our own offers carry this besides the text, so that the server's news of
// them isn't taken for a copy.
constexpr const char* own_mark = "application/x-framebridge";
// What password managers add to a copy that no one should keep.
constexpr const char* secret_mark = "x-kde-passwordManagerHint";
// Best first.
constexpr const char* text_types[]{"text/plain;charset=utf-8", "UTF8_STRING", "text/plain", "TEXT", "STRING"};

constexpr const char* picture_type = "image/png";

// Another program may take its time to read; the session must not wait for it.
void write_apart(int fd, std::string text) {
    std::thread([fd, text = std::move(text)] {
        sigset_t pipe;
        sigemptyset(&pipe);
        sigaddset(&pipe, SIGPIPE);
        pthread_sigmask(SIG_BLOCK, &pipe, nullptr); // a reader that went away is no reason to end
        std::size_t done = 0;
        while (done < text.size()) {
            const auto wrote = ::write(fd, text.data() + done, text.size() - done);
            if (wrote >= 0) {
                done += static_cast<std::size_t>(wrote);
            } else if (errno == EAGAIN) {
                pollfd ready{fd, POLLOUT, 0};
                if (::poll(&ready, 1, 5000) <= 0) {
                    break;
                }
            } else if (errno != EINTR) {
                break;
            }
        }
        ::close(fd);
    }).detach();
}

} // namespace

struct WaylandClipboard::Server {
    struct Offer {
        ext_data_control_offer_v1* handle{};
        std::vector<std::string> types;
        bool has(std::string_view type) const {
            return std::find(types.begin(), types.end(), type) != types.end();
        }
        ~Offer() { ext_data_control_offer_v1_destroy(handle); }
    };

    WaylandClipboard& board;
    std::filesystem::path socket;
    wl_display* display{};
    wl_registry* registry{};
    wl_seat* seat{};
    ext_data_control_manager_v1* manager{};
    ext_data_control_device_v1* device{};
    ext_data_control_source_v1* source{}; // ours, while the clipboard is
    std::vector<std::unique_ptr<Offer>> offers;
    bool waiting{}; // the PC's text came before we could offer it
    bool told{}; // what was there when we came is known; from here on, copies
    // The copy being read.
    int pipe{-1};
    std::string incoming;
    Clock::time_point asked{};

    Server(WaylandClipboard& owner, std::filesystem::path path) : board(owner), socket(std::move(path)) {}

    ~Server() {
        stop_reading();
        offers.clear();
        if (source) {
            ext_data_control_source_v1_destroy(source);
        }
        if (device) {
            ext_data_control_device_v1_destroy(device);
        }
        if (manager) {
            ext_data_control_manager_v1_destroy(manager);
        }
        if (seat) {
            wl_seat_destroy(seat);
        }
        if (registry) {
            wl_registry_destroy(registry);
        }
        if (display) {
            wl_display_disconnect(display);
        }
    }

    void start();
    // False when the server is gone.
    bool pump();
    void offer(const std::string& data);
    void selected(ext_data_control_offer_v1* handle);
    void read_from(const Offer& offer);
    void read_more();
    void stop_reading() {
        if (pipe >= 0) {
            ::close(pipe);
            pipe = -1;
        }
        incoming.clear();
    }
    void forget(ext_data_control_offer_v1* handle) {
        std::erase_if(offers, [handle](const auto& offer) { return offer->handle == handle; });
    }
};

void WaylandClipboard::Server::start() {
    static const wl_registry_listener globals{
        [](void* data, wl_registry* registry, std::uint32_t name, const char* interface, std::uint32_t) {
            auto& self = *static_cast<Server*>(data);
            if (!self.seat && std::strcmp(interface, wl_seat_interface.name) == 0) {
                self.seat = static_cast<wl_seat*>(wl_registry_bind(registry, name, &wl_seat_interface, 1));
            } else if (!self.manager && std::strcmp(interface, ext_data_control_manager_v1_interface.name) == 0) {
                self.manager = static_cast<ext_data_control_manager_v1*>(
                    wl_registry_bind(registry, name, &ext_data_control_manager_v1_interface, 1));
            }
            if (!self.seat || !self.manager || self.device) {
                return;
            }
            static const ext_data_control_device_v1_listener device_events{
                [](void* data, ext_data_control_device_v1*, ext_data_control_offer_v1* handle) {
                    auto& self = *static_cast<Server*>(data);
                    static const ext_data_control_offer_v1_listener offer_events{
                        [](void* data, ext_data_control_offer_v1*, const char* type) {
                            static_cast<Offer*>(data)->types.emplace_back(type);
                        }};
                    auto offer = std::make_unique<Offer>();
                    offer->handle = handle;
                    ext_data_control_offer_v1_add_listener(handle, &offer_events, offer.get());
                    self.offers.push_back(std::move(offer));
                },
                [](void* data, ext_data_control_device_v1*, ext_data_control_offer_v1* handle) {
                    static_cast<Server*>(data)->selected(handle);
                },
                [](void* data, ext_data_control_device_v1* device) {
                    ext_data_control_device_v1_destroy(device);
                    static_cast<Server*>(data)->device = nullptr;
                },
                [](void* data, ext_data_control_device_v1*, ext_data_control_offer_v1* handle) {
                    if (handle) {
                        static_cast<Server*>(data)->forget(handle); // the middle button's selection
                    }
                }};
            self.device = ext_data_control_manager_v1_get_data_device(self.manager, self.seat);
            ext_data_control_device_v1_add_listener(self.device, &device_events, data);
            std::cerr << "framebridge-agent: watching the clipboard of the desktop\n";
        },
        [](void*, wl_registry*, std::uint32_t) {}};
    registry = wl_display_get_registry(display);
    wl_registry_add_listener(registry, &globals, this);
    wl_display_flush(display);
}

bool WaylandClipboard::Server::pump() {
    while (wl_display_prepare_read(display) != 0) {
        if (wl_display_dispatch_pending(display) < 0) {
            return false;
        }
    }
    pollfd ready{wl_display_get_fd(display), POLLIN, 0};
    if (::poll(&ready, 1, 0) > 0) {
        if (wl_display_read_events(display) < 0) {
            return false;
        }
    } else {
        wl_display_cancel_read(display);
    }
    if (wl_display_dispatch_pending(display) < 0) {
        return false;
    }
    if (pipe >= 0) {
        read_more();
    }
    return wl_display_flush(display) >= 0 || errno == EAGAIN;
}

void WaylandClipboard::Server::offer(const std::string& data) {
    if (!device) {
        waiting = true;
        return;
    }
    waiting = false;
    if (data.empty()) {
        return;
    }
    static const ext_data_control_source_v1_listener events{
        [](void* data, ext_data_control_source_v1*, const char* type, std::int32_t fd) {
            const auto& text = static_cast<Server*>(data)->board.owned_;
            write_apart(fd, std::strcmp(type, own_mark) == 0 ? std::string() : text);
        },
        [](void* data, ext_data_control_source_v1* source) {
            auto& self = *static_cast<Server*>(data);
            if (self.source == source) {
                self.source = nullptr; // someone else copied
            }
            ext_data_control_source_v1_destroy(source);
        }};
    // The one before, if any, is cancelled by the server and goes then.
    source = ext_data_control_manager_v1_create_data_source(manager);
    ext_data_control_source_v1_add_listener(source, &events, this);
    if (board.picture_) {
        ext_data_control_source_v1_offer(source, picture_type);
    } else {
        for (const char* type : text_types) {
            ext_data_control_source_v1_offer(source, type);
        }
    }
    ext_data_control_source_v1_offer(source, own_mark);
    ext_data_control_device_v1_set_selection(device, source);
    wl_display_flush(display);
}

void WaylandClipboard::Server::selected(ext_data_control_offer_v1* handle) {
    stop_reading(); // of a copy that is no longer the clipboard
    const bool first = !std::exchange(told, true);
    if (first && waiting) {
        offers.clear();
        offer(board.owned_);
        return;
    }
    const auto found =
        std::find_if(offers.begin(), offers.end(), [handle](const auto& offer) { return offer->handle == handle; });
    if (found == offers.end()) {
        if (first) {
            offer(board.owned_); // a Desktop opened after the PC copied, with nothing of its own
        }
        return;
    }
    const auto& offer = **found;
    // As on X, a copy from before we came isn't news.
    if (!first && board.watch_ && !offer.has(own_mark) && !offer.has(secret_mark)) {
        read_from(offer);
    }
    // Only the clipboard's own offer is of use, and that one was asked already.
    offers.clear();
}

void WaylandClipboard::Server::read_from(const Offer& offer) {
    for (const char* type : text_types) {
        if (!offer.has(type)) {
            continue;
        }
        int ends[2];
        if (::pipe2(ends, O_CLOEXEC | O_NONBLOCK) != 0) {
            return;
        }
        // The writer is another program, which may not expect a pipe that
        // doesn't wait; the two ends keep their own flags.
        ::fcntl(ends[1], F_SETFL, 0);
        ext_data_control_offer_v1_receive(offer.handle, type, ends[1]);
        wl_display_flush(display); // sends the end along; ours can go then
        ::close(ends[1]);
        pipe = ends[0];
        asked = Clock::now();
        return;
    }
}

void WaylandClipboard::Server::read_more() {
    char part[16384];
    for (;;) {
        const auto got = ::read(pipe, part, sizeof part);
        if (got > 0) {
            incoming.append(part, static_cast<std::size_t>(got));
            if (incoming.size() > board.max_bytes_) {
                stop_reading(); // more than the PC takes
                return;
            }
        } else if (got == 0) {
            auto text = std::exchange(incoming, {});
            stop_reading();
            if (!text.empty()) {
                board.change_ = std::move(text);
            }
            return;
        } else if (errno != EINTR) {
            if (errno != EAGAIN) {
                stop_reading();
            }
            return;
        }
    }
}

std::filesystem::path WaylandClipboard::default_session() {
    const char* runtime = std::getenv("XDG_RUNTIME_DIR");
    const std::string base = runtime && *runtime ? runtime : "/run/user/" + std::to_string(::getuid());
    return std::filesystem::path(base) / "nested_plasma";
}

WaylandClipboard::WaylandClipboard(std::vector<std::filesystem::path> sessions, std::size_t max_bytes)
    : sessions_(std::move(sessions)), max_bytes_(max_bytes) {
    maintain();
}

WaylandClipboard::~WaylandClipboard() = default;

void WaylandClipboard::maintain() {
    for (auto& server : servers_) {
        if (server->pipe >= 0 && Clock::now() - server->asked > std::chrono::seconds(5)) {
            server->stop_reading(); // its owner never finished
        }
    }
    const auto look = [this](const std::filesystem::path& path) {
        std::error_code error;
        const bool known = std::any_of(servers_.begin(), servers_.end(),
                                       [&path](const auto& server) { return server->socket == path; });
        if (!known && std::filesystem::is_socket(path, error)) {
            connect(path);
        }
    };
    for (const auto& session : sessions_) {
        look(session);
        std::error_code error;
        for (const auto& entry : std::filesystem::directory_iterator(session, error)) {
            if (entry.path().filename().string().rfind("wayland-", 0) == 0) {
                look(entry.path());
            }
        }
    }
}

void WaylandClipboard::connect(const std::filesystem::path& socket) {
    auto* display = wl_display_connect(socket.c_str());
    if (!display) {
        return; // a socket left behind by a session that ended
    }
    auto server = std::make_unique<Server>(*this, socket);
    server->display = display;
    server->start();
    servers_.push_back(std::move(server));
}

std::vector<int> WaylandClipboard::fds() const {
    std::vector<int> result;
    for (const auto& server : servers_) {
        result.push_back(wl_display_get_fd(server->display));
        if (server->pipe >= 0) {
            result.push_back(server->pipe);
        }
    }
    return result;
}

void WaylandClipboard::process() {
    std::erase_if(servers_, [](const auto& server) { return !server->pump(); });
}

std::optional<std::string> WaylandClipboard::take_change() {
    return std::exchange(change_, std::nullopt);
}

void WaylandClipboard::set(const std::string& text) {
    owned_ = text;
    picture_ = false;
    offer_owned();
}

void WaylandClipboard::set_picture(std::string png) {
    owned_ = std::move(png);
    picture_ = true;
    offer_owned();
}

void WaylandClipboard::offer_owned() {
    change_.reset();
    for (auto& server : servers_) {
        server->stop_reading();
        server->offer(owned_);
    }
}

std::string WaylandClipboard::describe() const {
    const bool any = std::any_of(servers_.begin(), servers_.end(), [](const auto& server) { return server->device; });
    return any ? "desktop" : "";
}

} // namespace framebridge
