// The Desktop's clipboard against a small Wayland server of our own: no real
// clipboard is read or written.
#include "wayland_clipboard.hpp"

#include "ext-data-control-v1-server-protocol.h"

#include <algorithm>
#include <chrono>
#include <csignal>
#include <cstdlib>
#include <fcntl.h>
#include <functional>
#include <iostream>
#include <stdexcept>
#include <string>
#include <thread>
#include <unistd.h>
#include <vector>
#include <wayland-server.h>

namespace {

const std::string utf8 = "text/plain;charset=utf-8";

void check(bool holds, const std::string& what) {
    if (!holds) {
        throw std::runtime_error(what);
    }
}

// A desktop with one clipboard, which its application (copy(), paste()) and
// the clipboard managers connected to it share.
class Desktop {
  public:
    explicit Desktop(const std::filesystem::path& folder) {
        ::setenv("XDG_RUNTIME_DIR", folder.c_str(), 1);
        display_ = wl_display_create();
        check(wl_display_add_socket(display_, "wayland-0") == 0, "no socket for the server");
        wl_global_create(display_, &wl_seat_interface, 1, this,
                         [](wl_client* client, void*, std::uint32_t version, std::uint32_t id) {
                             wl_resource_create(client, &wl_seat_interface, static_cast<int>(version), id);
                         });
        wl_global_create(display_, &ext_data_control_manager_v1_interface, 1, this, bind_manager);
    }
    ~Desktop() {
        wl_display_destroy_clients(display_);
        wl_display_destroy(display_);
        for (auto& writer : writers_) {
            writer.join();
        }
    }

    void copy(std::string text, std::vector<std::string> types = {utf8}) {
        source_ = nullptr;
        text_ = std::move(text);
        types_ = std::move(types);
        announce();
    }
    bool offers(const std::string& type) const {
        return std::find(types_.begin(), types_.end(), type) != types_.end();
    }
    bool from_manager() const { return source_ != nullptr; }
    int reads() const { return reads_; }
    // Asks the manager that holds the clipboard for its text.
    int paste(const std::string& type) {
        int ends[2];
        check(::pipe2(ends, O_CLOEXEC | O_NONBLOCK) == 0, "no pipe");
        ext_data_control_source_v1_send_send(source_, type.c_str(), ends[1]);
        ::close(ends[1]);
        return ends[0];
    }
    void step() {
        wl_event_loop_dispatch(wl_display_get_event_loop(display_), 0);
        wl_display_flush_clients(display_);
    }

  private:
    struct Source {
        Desktop* desktop;
        std::vector<std::string> types;
    };

    static void destroy(wl_client*, wl_resource* resource) { wl_resource_destroy(resource); }

    static void bind_manager(wl_client* client, void* data, std::uint32_t version, std::uint32_t id) {
        static const struct ext_data_control_manager_v1_interface requests{
            [](wl_client* client, wl_resource* manager, std::uint32_t id) {
                static const struct ext_data_control_source_v1_interface requests{
                    [](wl_client*, wl_resource* source, const char* type) {
                        static_cast<Source*>(wl_resource_get_user_data(source))->types.emplace_back(type);
                    },
                    destroy};
                auto* source = wl_resource_create(client, &ext_data_control_source_v1_interface, 1, id);
                auto* desktop = static_cast<Desktop*>(wl_resource_get_user_data(manager));
                wl_resource_set_implementation(source, &requests, new Source{desktop, {}}, [](wl_resource* gone) {
                    auto* source = static_cast<Source*>(wl_resource_get_user_data(gone));
                    if (source->desktop->source_ == gone) {
                        source->desktop->source_ = nullptr;
                    }
                    delete source;
                });
            },
            [](wl_client* client, wl_resource* manager, std::uint32_t id, wl_resource*) {
                static const struct ext_data_control_device_v1_interface requests{
                    [](wl_client*, wl_resource* device, wl_resource* source) {
                        static_cast<Desktop*>(wl_resource_get_user_data(device))->take(source);
                    },
                    destroy, [](wl_client*, wl_resource*, wl_resource*) {}};
                auto* desktop = static_cast<Desktop*>(wl_resource_get_user_data(manager));
                desktop->device_ = wl_resource_create(client, &ext_data_control_device_v1_interface, 1, id);
                wl_resource_set_implementation(desktop->device_, &requests, desktop, [](wl_resource* gone) {
                    static_cast<Desktop*>(wl_resource_get_user_data(gone))->device_ = nullptr;
                });
                desktop->announce();
            },
            destroy};
        auto* manager = wl_resource_create(client, &ext_data_control_manager_v1_interface, static_cast<int>(version), id);
        wl_resource_set_implementation(manager, &requests, data, nullptr);
    }

    void take(wl_resource* source) {
        if (source_ && source_ != source) {
            ext_data_control_source_v1_send_cancelled(source_);
        }
        source_ = source;
        types_ = source ? static_cast<Source*>(wl_resource_get_user_data(source))->types : std::vector<std::string>{};
        announce();
    }

    // Tells the manager what the clipboard holds now.
    void announce() {
        if (!device_) {
            return;
        }
        if (types_.empty()) {
            ext_data_control_device_v1_send_selection(device_, nullptr);
            return;
        }
        static const struct ext_data_control_offer_v1_interface requests{
            [](wl_client*, wl_resource* offer, const char*, std::int32_t fd) {
                auto& desktop = *static_cast<Desktop*>(wl_resource_get_user_data(offer));
                ++desktop.reads_;
                desktop.writers_.emplace_back([fd, text = desktop.text_] {
                    std::size_t done = 0;
                    while (done < text.size()) {
                        const auto wrote = ::write(fd, text.data() + done, text.size() - done);
                        if (wrote <= 0) {
                            break;
                        }
                        done += static_cast<std::size_t>(wrote);
                    }
                    ::close(fd);
                });
            },
            destroy};
        auto* offer = wl_resource_create(wl_resource_get_client(device_), &ext_data_control_offer_v1_interface, 1, 0);
        wl_resource_set_implementation(offer, &requests, this, nullptr);
        ext_data_control_device_v1_send_data_offer(device_, offer);
        for (const auto& type : types_) {
            ext_data_control_offer_v1_send_offer(offer, type.c_str());
        }
        ext_data_control_device_v1_send_selection(device_, offer);
    }

    wl_display* display_{};
    wl_resource* device_{};
    wl_resource* source_{}; // the manager's, while the clipboard is its
    std::string text_;
    std::vector<std::string> types_;
    int reads_{};
    std::vector<std::thread> writers_;
};

class Room {
  public:
    Room() {
        char name[] = "/tmp/framebridge-clipboard-XXXXXX";
        check(::mkdtemp(name) != nullptr, "no folder for the test");
        folder = name;
    }
    ~Room() { std::filesystem::remove_all(folder); }
    std::filesystem::path folder;
};

// Lets both sides talk until `done`, or for a while when it never is.
bool run(Desktop& desktop, framebridge::Clipboard& board, const std::function<bool()>& done,
         std::chrono::milliseconds limit = std::chrono::seconds(5)) {
    const auto until = std::chrono::steady_clock::now() + limit;
    while (std::chrono::steady_clock::now() < until) {
        desktop.step();
        board.process();
        if (done()) {
            return true;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
    return false;
}

void settle(Desktop& desktop, framebridge::Clipboard& board) {
    run(desktop, board, [] { return false; }, std::chrono::milliseconds(100));
}

std::string pasted(Desktop& desktop, framebridge::Clipboard& board, const std::string& type = utf8) {
    const int pipe = desktop.paste(type);
    std::string text;
    const bool whole = run(desktop, board, [&] {
        char part[4096];
        for (;;) {
            const auto got = ::read(pipe, part, sizeof part);
            if (got <= 0) {
                return got == 0;
            }
            text.append(part, static_cast<std::size_t>(got));
        }
    });
    ::close(pipe);
    check(whole, "the paste never ended");
    return text;
}

std::string copied(Desktop& desktop, framebridge::Clipboard& board) {
    std::string text;
    run(desktop, board, [&] {
        if (auto change = board.take_change()) {
            text = *change;
            return true;
        }
        return false;
    });
    return text;
}

void pc_to_desktop() {
    Room room;
    Desktop desktop(room.folder);
    framebridge::WaylandClipboard board({room.folder});
    board.set_watch(true);
    settle(desktop, board);
    const std::string large(300000, 'x'); // more than a pipe holds
    for (const std::string& text : {std::string("from the pc"), std::string("ещё раз"), large}) {
        board.set(text);
        settle(desktop, board);
        check(desktop.from_manager() && desktop.offers(utf8), "the text isn't offered");
        check(pasted(desktop, board) == text, "another text was pasted");
        check(!board.take_change(), "our own text came back as a copy");
    }
}

void picture_to_desktop() {
    Room room;
    Desktop desktop(room.folder);
    framebridge::WaylandClipboard board({room.folder / "wayland-0"});
    board.set_watch(true);
    settle(desktop, board);
    board.set_picture("PNG");
    settle(desktop, board);
    check(desktop.from_manager() && desktop.offers("image/png") && !desktop.offers(utf8), "it isn't offered as a picture");
    check(pasted(desktop, board, "image/png") == "PNG", "another picture was pasted");
    board.set("text");
    settle(desktop, board);
    check(desktop.offers(utf8) && pasted(desktop, board) == "text", "text after a picture");
}

void desktop_to_pc() {
    Room room;
    Desktop desktop(room.folder);
    desktop.copy("from before");
    framebridge::WaylandClipboard board({room.folder}, 500000);
    board.set_watch(true);
    settle(desktop, board);
    check(!board.take_change(), "what was there before came as a copy");
    desktop.copy("скопировано");
    check(copied(desktop, board) == "скопировано", "a copy didn't come");
    const std::string large(300000, 'y');
    desktop.copy(large);
    check(copied(desktop, board) == large, "a large copy didn't come whole");
    desktop.copy(std::string(600000, 'z'));
    settle(desktop, board);
    check(!board.take_change(), "a copy over the limit came");
    desktop.copy("plain", {"text/html", "text/plain"});
    check(copied(desktop, board) == "plain", "a copy as plain text didn't come");
}

void not_read() {
    Room room;
    Desktop desktop(room.folder);
    framebridge::WaylandClipboard board({room.folder});
    settle(desktop, board);
    desktop.copy("nobody asked");
    settle(desktop, board);
    board.set_watch(true);
    desktop.copy("password", {utf8, "x-kde-passwordManagerHint"});
    settle(desktop, board);
    desktop.copy("picture", {"image/png"});
    settle(desktop, board);
    check(desktop.reads() == 0, "it was read");
}

void desktop_comes_and_goes() {
    Room room;
    framebridge::WaylandClipboard board({room.folder});
    check(board.describe().empty(), "a desktop is there without one");
    board.set("copied earlier");
    {
        Desktop desktop(room.folder);
        board.maintain();
        check(run(desktop, board, [&] { return desktop.from_manager(); }), "the pc's text isn't offered to a new desktop");
        check(pasted(desktop, board) == "copied earlier", "another text was pasted");
        check(board.describe() == "desktop", "the desktop isn't told of");
    }
    board.process();
    check(board.describe().empty() && board.fds().empty(), "a closed desktop is still there");
    Desktop desktop(room.folder);
    desktop.copy("its own");
    board.maintain();
    board.set("sent at once"); // before the server has said anything
    check(run(desktop, board, [&] { return desktop.from_manager(); }), "a text sent while connecting got lost");
}

} // namespace

int main() {
    std::signal(SIGPIPE, SIG_IGN);
    const std::pair<const char*, void (*)()> tests[]{
        {"the pc's text is pasted on the desktop", pc_to_desktop},
        {"a picture is pasted on the desktop", picture_to_desktop},
        {"a copy on the desktop goes to the pc", desktop_to_pc},
        {"passwords, pictures and copies nobody asked for aren't read", not_read},
        {"the desktop opens and closes", desktop_comes_and_goes},
    };
    int failed = 0;
    for (const auto& [name, test] : tests) {
        try {
            test();
            std::cout << "ok      " << name << '\n';
        } catch (const std::exception& error) {
            ++failed;
            std::cout << "FAILED  " << name << ": " << error.what() << '\n';
        }
    }
    return failed;
}
