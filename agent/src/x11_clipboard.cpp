#include "x11_clipboard.hpp"

#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iostream>
#include <map>
#include <sys/stat.h>
#include <xcb/res.h>
#include <xcb/xcb.h>
#include <xcb/xfixes.h>
#include <utility>

namespace framebridge {

struct X11Clipboard::Display {
    std::string name;
    xcb_connection_t* connection{};
    xcb_window_t window{};
    xcb_atom_t clipboard{}, targets{}, utf8{}, text{}, string{}, incr{}, property{};
    std::uint8_t xfixes_event{};
    bool has_res{};
    bool owned{};
    ~Display() {
        if (connection) {
            xcb_disconnect(connection); // gives up the selection
        }
    }
};

namespace {

xcb_atom_t intern(xcb_connection_t* connection, const char* name) {
    auto cookie = xcb_intern_atom(connection, 0, static_cast<std::uint16_t>(std::strlen(name)), name);
    auto* reply = xcb_intern_atom_reply(connection, cookie, nullptr);
    const xcb_atom_t atom = reply ? reply->atom : xcb_atom_t{XCB_ATOM_NONE};
    std::free(reply);
    return atom;
}

// The process name of the client that owns `window`, through XRes; empty
// when the server can't tell.
std::string owner_process(xcb_connection_t* connection, xcb_window_t window) {
    xcb_res_client_id_spec_t spec{window, XCB_RES_CLIENT_ID_MASK_LOCAL_CLIENT_PID};
    auto cookie = xcb_res_query_client_ids(connection, 1, &spec);
    auto* reply = xcb_res_query_client_ids_reply(connection, cookie, nullptr);
    if (!reply) {
        return {};
    }
    std::string name;
    auto iterator = xcb_res_query_client_ids_ids_iterator(reply);
    for (; iterator.rem; xcb_res_client_id_value_next(&iterator)) {
        if ((iterator.data->spec.mask & XCB_RES_CLIENT_ID_MASK_LOCAL_CLIENT_PID) &&
            xcb_res_client_id_value_value_length(iterator.data) >= 1) {
            const auto pid = *xcb_res_client_id_value_value(iterator.data);
            std::ifstream comm("/proc/" + std::to_string(pid) + "/comm");
            std::getline(comm, name);
            break;
        }
    }
    std::free(reply);
    return name;
}

// Full Keyboard's own transient clipboard writes, which are not copies.
bool keyboard_owner(const std::string& process) {
    return process == "framekeyboard";
}

} // namespace

X11Clipboard::X11Clipboard(std::filesystem::path sockets, std::size_t max_bytes)
    : sockets_(std::move(sockets)), max_bytes_(max_bytes) {
    maintain();
}

X11Clipboard::~X11Clipboard() = default;

void X11Clipboard::maintain() {
    std::erase_if(displays_, [](const auto& display) {
        return xcb_connection_has_error(display->connection) != 0;
    });
    std::error_code error;
    for (const auto& entry : std::filesystem::directory_iterator(sockets_, error)) {
        const auto file = entry.path().filename().string();
        if (file.size() < 2 || file[0] != 'X') {
            continue;
        }
        const auto name = ":" + file.substr(1);
        bool known = false;
        for (const auto& display : displays_) {
            known |= display->name == name;
        }
        if (known) {
            continue;
        }
        // Each attempt puts the server's refusal in the log. A display
        // started anew has a new socket and is asked at once.
        const auto made = std::filesystem::last_write_time(entry.path(), error);
        const auto now = std::chrono::steady_clock::now();
        if (const auto refusal = refused_.find(name);
            refusal != refused_.end() && refusal->second.socket == made && now < refusal->second.until) {
            continue;
        }
        if (connect(name)) {
            refused_.erase(name);
        } else {
            refused_[name] = {made, now + std::chrono::minutes(1)};
        }
    }
}

bool X11Clipboard::connect(const std::string& name) {
    // A display that wants an auth file we lack, such as the Desktop's own
    // Xwayland, refuses (WaylandClipboard serves that one).
    int screen_number = 0;
    auto* connection = xcb_connect(name.c_str(), &screen_number);
    if (xcb_connection_has_error(connection)) {
        xcb_disconnect(connection);
        return false;
    }
    auto display = std::make_unique<Display>();
    display->name = name;
    display->connection = connection;
    const auto* xfixes = xcb_get_extension_data(connection, &xcb_xfixes_id);
    if (!xfixes || !xfixes->present) {
        return false; // without change notices there is nothing to watch
    }
    display->xfixes_event = xfixes->first_event;
    std::free(xcb_xfixes_query_version_reply(connection, xcb_xfixes_query_version(connection, 5, 0),
                                             nullptr));
    const auto* res = xcb_get_extension_data(connection, &xcb_res_id);
    display->has_res = res && res->present;

    auto iterator = xcb_setup_roots_iterator(xcb_get_setup(connection));
    for (int i = 0; i < screen_number && iterator.rem; ++i) {
        xcb_screen_next(&iterator);
    }
    display->window = xcb_generate_id(connection);
    const std::uint32_t events = XCB_EVENT_MASK_PROPERTY_CHANGE;
    xcb_create_window(connection, XCB_COPY_FROM_PARENT, display->window, iterator.data->root, 0, 0,
                      1, 1, 0, XCB_WINDOW_CLASS_INPUT_ONLY, XCB_COPY_FROM_PARENT,
                      XCB_CW_EVENT_MASK, &events);
    display->clipboard = intern(connection, "CLIPBOARD");
    display->targets = intern(connection, "TARGETS");
    display->utf8 = intern(connection, "UTF8_STRING");
    display->text = intern(connection, "TEXT");
    display->string = XCB_ATOM_STRING;
    display->incr = intern(connection, "INCR");
    display->property = intern(connection, "FRAMEBRIDGE_SELECTION");
    xcb_xfixes_select_selection_input(connection, display->window, display->clipboard,
                                      XCB_XFIXES_SELECTION_EVENT_MASK_SET_SELECTION_OWNER);
    xcb_flush(connection);
    std::cerr << "framebridge-agent: watching the clipboard of X display " << name << '\n';
    displays_.push_back(std::move(display));
    return true;
}

std::vector<int> X11Clipboard::fds() const {
    std::vector<int> result;
    for (const auto& display : displays_) {
        result.push_back(xcb_get_file_descriptor(display->connection));
    }
    return result;
}

void X11Clipboard::process() {
    for (auto& display : displays_) {
        handle(*display);
    }
}

void X11Clipboard::handle(Display& display) {
    auto* connection = display.connection;
    while (auto* event = xcb_poll_for_event(connection)) {
        const auto type = event->response_type & 0x7f;
        if (type == display.xfixes_event + XCB_XFIXES_SELECTION_NOTIFY) {
            const auto* notify = reinterpret_cast<xcb_xfixes_selection_notify_event_t*>(event);
            if (notify->owner != display.window) {
                display.owned = false;
            }
            if (watch_ && notify->owner != XCB_WINDOW_NONE && notify->owner != display.window &&
                !(display.has_res && keyboard_owner(owner_process(connection, notify->owner)))) {
                // Ask for the new text; it arrives as a SelectionNotify.
                xcb_delete_property(connection, display.window, display.property);
                xcb_convert_selection(connection, display.window, display.clipboard, display.utf8,
                                      display.property, notify->selection_timestamp);
                xcb_flush(connection);
            }
        } else if (type == XCB_SELECTION_NOTIFY) {
            const auto* notify = reinterpret_cast<xcb_selection_notify_event_t*>(event);
            if (notify->requestor == display.window && notify->property != XCB_ATOM_NONE) {
                const auto words = static_cast<std::uint32_t>((max_bytes_ + 3) / 4);
                auto cookie = xcb_get_property(connection, 1, display.window, notify->property,
                                               XCB_GET_PROPERTY_TYPE_ANY, 0, words);
                auto* reply = xcb_get_property_reply(connection, cookie, nullptr);
                // INCR (a transfer in parts) means text larger than we take,
                // and so does a reply with bytes left over.
                if (reply && reply->type != display.incr && reply->format == 8 &&
                    reply->bytes_after == 0 &&
                    (reply->type == display.utf8 || reply->type == display.string)) {
                    std::string text(static_cast<const char*>(xcb_get_property_value(reply)),
                                     static_cast<std::size_t>(xcb_get_property_value_length(reply)));
                    if (!text.empty() && text != last_) {
                        last_ = text;
                        change_ = std::move(text);
                    }
                }
                std::free(reply);
            }
        } else if (type == XCB_SELECTION_REQUEST) {
            const auto* request = reinterpret_cast<xcb_selection_request_event_t*>(event);
            xcb_atom_t property =
                request->property == XCB_ATOM_NONE ? request->target : request->property;
            if (!display.owned || request->selection != display.clipboard) {
                property = XCB_ATOM_NONE;
            } else if (request->target == display.targets) {
                const xcb_atom_t offered[]{display.targets, display.utf8, display.text,
                                           display.string};
                xcb_change_property(connection, XCB_PROP_MODE_REPLACE, request->requestor, property,
                                    XCB_ATOM_ATOM, 32, 4, offered);
            } else if ((request->target == display.utf8 || request->target == display.text ||
                        request->target == display.string) &&
                       owned_.size() / 4 + 64 < xcb_get_maximum_request_length(connection)) {
                xcb_change_property(connection, XCB_PROP_MODE_REPLACE, request->requestor, property,
                                    display.utf8, 8, static_cast<std::uint32_t>(owned_.size()),
                                    owned_.data());
            } else {
                property = XCB_ATOM_NONE; // a format we do not offer, or too large to send whole
            }
            xcb_selection_notify_event_t notify{};
            notify.response_type = XCB_SELECTION_NOTIFY;
            notify.time = request->time;
            notify.requestor = request->requestor;
            notify.selection = request->selection;
            notify.target = request->target;
            notify.property = property;
            xcb_send_event(connection, 0, request->requestor, XCB_EVENT_MASK_NO_EVENT,
                           reinterpret_cast<const char*>(&notify));
            xcb_flush(connection);
        } else if (type == XCB_SELECTION_CLEAR) {
            display.owned = false;
        }
        std::free(event);
    }
}

std::optional<std::string> X11Clipboard::take_change() {
    return std::exchange(change_, std::nullopt);
}

void X11Clipboard::set(const std::string& text) {
    owned_ = text;
    last_ = text; // our own copy must not come back as a change
    change_.reset();
    for (auto& display : displays_) {
        xcb_set_selection_owner(display->connection, display->window, display->clipboard,
                                XCB_CURRENT_TIME);
        auto cookie = xcb_get_selection_owner(display->connection, display->clipboard);
        auto* reply = xcb_get_selection_owner_reply(display->connection, cookie, nullptr);
        display->owned = reply && reply->owner == display->window;
        std::free(reply);
    }
}

std::string X11Clipboard::describe() const {
    std::string result;
    for (const auto& display : displays_) {
        result += (result.empty() ? "" : " ") + display->name;
    }
    return result.empty() ? "no X display" : "X " + result;
}

} // namespace framebridge
