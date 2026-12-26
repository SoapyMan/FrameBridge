// Checks the agent's X11Clipboard, which framebridge-clipboard shares, on the
// display in DISPLAY: use one of its own (xvfb-run), the clipboard changes.
#include "x11_clipboard.hpp"

#include <algorithm>
#include <chrono>
#include <cstdlib>
#include <cstring>
#include <functional>
#include <iostream>
#include <stdexcept>
#include <thread>
#include <utility>
#include <vector>
#include <xcb/xcb.h>

namespace {

void check(bool holds, const char* what) {
    if (!holds) {
        throw std::runtime_error(what);
    }
}

// Another program on the display.
class Program {
  public:
    explicit Program(const char* display) : connection_(xcb_connect(display, nullptr)) {
        check(!xcb_connection_has_error(connection_), "no display");
        window_ = xcb_generate_id(connection_);
        const auto* screen = xcb_setup_roots_iterator(xcb_get_setup(connection_)).data;
        xcb_create_window(connection_, XCB_COPY_FROM_PARENT, window_, screen->root, 0, 0, 1, 1, 0,
                          XCB_WINDOW_CLASS_INPUT_ONLY, XCB_COPY_FROM_PARENT, 0, nullptr);
        xcb_flush(connection_);
    }
    ~Program() { xcb_disconnect(connection_); }

    // Offers `text` and says it is of these types; none: doesn't tell.
    void copy(std::string text, std::vector<const char*> types) {
        text_ = std::move(text);
        types_.clear();
        for (const char* type : types) {
            types_.push_back(atom(type));
        }
        reads = 0;
        xcb_set_selection_owner(connection_, window_, atom("CLIPBOARD"), XCB_CURRENT_TIME);
        xcb_flush(connection_);
    }
    void ask(const char* type) {
        answered = false;
        pasted.clear();
        xcb_convert_selection(connection_, window_, atom("CLIPBOARD"), atom(type), atom("PASTED"), XCB_CURRENT_TIME);
        xcb_flush(connection_);
    }
    bool offered(const char* type) {
        const auto wanted = atom(type);
        const auto* list = reinterpret_cast<const xcb_atom_t*>(pasted.data());
        return std::find(list, list + pasted.size() / 4, wanted) != list + pasted.size() / 4;
    }
    void process() {
        while (auto* event = xcb_poll_for_event(connection_)) {
            const auto type = event->response_type & 0x7f;
            if (type == XCB_SELECTION_REQUEST) {
                answer(*reinterpret_cast<xcb_selection_request_event_t*>(event));
            } else if (type == XCB_SELECTION_NOTIFY) {
                const auto& notify = *reinterpret_cast<xcb_selection_notify_event_t*>(event);
                answered = true;
                if (notify.property != XCB_ATOM_NONE) {
                    auto* reply = xcb_get_property_reply(
                        connection_, xcb_get_property(connection_, 1, window_, notify.property, 0, 0, 8 << 20), nullptr);
                    pasted.assign(static_cast<const char*>(xcb_get_property_value(reply)),
                                  static_cast<std::size_t>(xcb_get_property_value_length(reply)));
                    std::free(reply);
                }
            }
            std::free(event);
        }
    }
    int reads{}; // of the text itself
    std::function<void()> before_text; // called when it is asked for, before the answer
    bool answered{};
    std::string pasted;

  private:
    xcb_atom_t atom(const char* name) {
        auto* reply = xcb_intern_atom_reply(
            connection_, xcb_intern_atom(connection_, 0, static_cast<std::uint16_t>(std::strlen(name)), name), nullptr);
        const auto result = reply->atom;
        std::free(reply);
        return result;
    }
    void answer(const xcb_selection_request_event_t& request) {
        xcb_selection_notify_event_t notify{};
        notify.response_type = XCB_SELECTION_NOTIFY;
        notify.requestor = request.requestor;
        notify.selection = request.selection;
        notify.target = request.target;
        notify.property = request.property;
        if (request.target == atom("TARGETS")) {
            if (types_.empty()) {
                notify.property = XCB_ATOM_NONE;
            } else {
                xcb_change_property(connection_, XCB_PROP_MODE_REPLACE, request.requestor, request.property, XCB_ATOM_ATOM, 32,
                                    static_cast<std::uint32_t>(types_.size()), types_.data());
            }
        } else {
            ++reads;
            if (before_text) {
                std::exchange(before_text, nullptr)();
            }
            xcb_change_property(connection_, XCB_PROP_MODE_REPLACE, request.requestor, request.property, request.target, 8,
                                static_cast<std::uint32_t>(text_.size()), text_.data());
        }
        xcb_send_event(connection_, 0, request.requestor, 0, reinterpret_cast<const char*>(&notify));
        xcb_flush(connection_);
    }
    xcb_connection_t* connection_;
    xcb_window_t window_{};
    std::string text_;
    std::vector<xcb_atom_t> types_;
};

// Lets both work until `done`, or for a while.
bool run(Program& other, framebridge::X11Clipboard& board, const std::function<bool()>& done, int milliseconds = 2000) {
    const auto until = std::chrono::steady_clock::now() + std::chrono::milliseconds(milliseconds);
    while (std::chrono::steady_clock::now() < until) {
        other.process();
        board.process();
        if (done()) {
            return true;
        }
    }
    return false;
}

std::string copied(Program& other, framebridge::X11Clipboard& board, int milliseconds = 2000) {
    std::optional<std::string> change;
    run(other, board, [&] { return (change = board.take_change()).has_value(); }, milliseconds);
    return change.value_or("");
}

std::string pasted(Program& other, framebridge::X11Clipboard& board, const char* type) {
    other.ask(type);
    check(run(other, board, [&] { return other.answered; }), "no answer");
    return other.pasted;
}

} // namespace

int main() {
    const char* display = std::getenv("DISPLAY");
    if (!display) {
        std::cerr << "no DISPLAY\n";
        return 77;
    }
    try {
        framebridge::X11Clipboard board("/tmp/.X11-unix", 1024 * 1024, display);
        check(board.describe() == std::string("X ") + display, "not that display");
        Program other(display);

        other.copy("nobody asked", {"UTF8_STRING"});
        check(copied(other, board, 200).empty() && other.reads == 0, "read without being asked");
        board.set_watch(true);
        other.copy("скопировано", {"TARGETS", "UTF8_STRING"});
        check(copied(other, board) == "скопировано", "a copy didn't come");
        other.copy("from an old program", {});
        check(copied(other, board) == "from an old program", "a copy of a program that doesn't tell its types didn't come");
        other.copy("password", {"TARGETS", "UTF8_STRING", "x-kde-passwordManagerHint"});
        check(copied(other, board, 300).empty() && other.reads == 0, "a password was read");
        // The password comes after the text's types were told, and the board
        // hears of it before the answer to what it asked of the text.
        other.before_text = [&] {
            other.copy("password", {"TARGETS", "UTF8_STRING", "x-kde-passwordManagerHint"});
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
            board.process();
        };
        other.copy("text before it", {"TARGETS", "UTF8_STRING"});
        check(copied(other, board, 300) != "password", "a password right after a text came");
        std::cout << "ok      copies\n";

        board.set("с Frame");
        check(pasted(other, board, "UTF8_STRING") == "с Frame", "another text was pasted");
        check(!board.take_change(), "our own text came back");
        std::string picture = "\x89PNG";
        picture.append(5 << 20, 'x');
        board.set_picture(picture);
        pasted(other, board, "TARGETS");
        check(other.offered("image/png") && !other.offered("UTF8_STRING"), "it isn't offered as a picture");
        check(pasted(other, board, "image/png") == picture, "another picture was pasted");
        check(pasted(other, board, "UTF8_STRING").empty(), "a picture was pasted as text");
        board.set("text again");
        check(pasted(other, board, "UTF8_STRING") == "text again", "text after a picture");
        std::cout << "ok      pastes\n";
    } catch (const std::exception& error) {
        std::cout << "FAILED  " << error.what() << '\n';
        return 1;
    }
    return 0;
}
