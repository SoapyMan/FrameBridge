/* FrameBridge wire protocol, version 2 (see docs/protocol.md).
 *
 * Plain C11, no dependencies, no allocation: an encoder for single frames and
 * an incremental decoder that a caller feeds with whatever bytes a stream read
 * returned. Shared by the Frame agent and meant to be embeddable in any
 * keyboard that wants to accept remote physical keys (MIT, like the rest of
 * this repository).
 *
 * After the text handshake ("FRAMEBRIDGE 2\n" from the client, "OK 2 ...\n" from
 * the server) every message is a frame:
 *
 *   u8  type
 *   u32 length of payload, little endian, at most FBR_MAX_PAYLOAD
 *   payload
 */
#ifndef FRAMEBRIDGE_PROTOCOL_H
#define FRAMEBRIDGE_PROTOCOL_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define FBR_VERSION 2
#define FBR_HELLO "FRAMEBRIDGE 2\n"
#define FBR_HEADER_SIZE 5u
/* A clipboard text of 1 MiB plus its sequence number fits. */
#define FBR_MAX_PAYLOAD (1024u * 1024u + 64u)
/* The longest handshake line either side accepts, newline included. */
#define FBR_MAX_LINE 256u

enum fbr_type {
    /* client -> server: u16 evdev code (LE), u8 value (0 up, 1 down).
     * Never repeats: the receiving side repeats held keys itself. */
    FBR_KEY = 1,
    /* both ways, empty: sent at least every FBR_HEARTBEAT_MS. */
    FBR_HEARTBEAT = 2,
    /* client -> server, empty: release every key and mouse button this
     * client holds. */
    FBR_RELEASE_ALL = 3,
    /* client -> server: i16 dx, i16 dy (LE), relative pointer motion in
     * the PC's pixels after its own acceleration. A receiver may scale it. */
    FBR_MOUSE_MOVE = 4,
    /* client -> server: i16 vertical, i16 horizontal (LE), in 1/120 of a
     * wheel notch; positive is away from the user (up) and right. */
    FBR_MOUSE_WHEEL = 5,
    /* client -> server: u16 evdev button code (BTN_LEFT 0x110 ...), u8 value
     * (0 up, 1 down). */
    FBR_MOUSE_BUTTON = 6,
    /* both ways: u64 sequence (LE), then UTF-8 text without a terminator. */
    FBR_CLIPBOARD = 10,
    /* client -> server: UTF-8 "key=value" lines, each ending in '\n'.
     * Unknown keys are ignored. Known: clipboard=off|to-frame|to-pc|both,
     * layout=<XKB layout> (empty: the Frame's own again). */
    FBR_SETTINGS = 12,
    /* client -> server: u16 width, u16 height (LE), then width * height
     * RGBA pixels, rows top first: a picture the server shows in VR while
     * the PC's keyboard is captured. Empty: hide it. */
    FBR_BANNER = 13,
    /* client -> server: u8 1 to keep the room the cameras show, 0 for black
     * in its place: take a picture of what the wearer sees. */
    FBR_SCREENSHOT = 14,
    /* client -> server: u8 1 (first) or 2 (nearly empty), then a picture as
     * in BANNER: the battery warning the server keeps and shows in VR by
     * itself, also without a client. */
    FBR_BATTERY_BANNER = 15,
    /* client -> server: empty: sleep now, unless the headset is on. */
    FBR_SLEEP = 16,
    /* server -> client: a keyboard is open on the Frame (docs/protocol.md):
     * u8 shown, u8 target (enum fbr_target), u8 typing_ok, UTF-8 language. */
    FBR_PANEL = 20,
    /* server -> client: u8 worn, u8 controllers (1: a real one is on),
     * whenever the headset goes on or off. */
    FBR_HEADSET = 21,
    /* server -> client: u32 size of the whole PNG, u32 offset of this part
     * (LE), then the part: the picture SCREENSHOT asked for, in order. A
     * size of 0: there is none. */
    FBR_PICTURE = 22,
    /* server -> client: u8 percent, u8 state (0 discharging, 1 charging,
     * 2 full), u8 external power: the Frame's battery, first and on change. */
    FBR_BATTERY = 23,
    /* server -> client: u8 level (0 info, 1 warning, 2 error), UTF-8 text.
     * Never carries typed text or clipboard contents. */
    FBR_STATUS = 30,
};

enum fbr_target {
    FBR_TARGET_NONE = 0,
    FBR_TARGET_LOCAL = 1,
    FBR_TARGET_STEAM_FIELD = 2,
    FBR_TARGET_STEAM_STREAM = 3,
    FBR_TARGET_MOONLIGHT = 4,
};

#define FBR_HEARTBEAT_MS 500
/* The server's instead while the client captures (SETTINGS captured=1): with
 * power save on, a Wi-Fi chip that has just sent something stays awake, and
 * what arrives meanwhile isn't held back at the access point. */
#define FBR_CAPTURE_HEARTBEAT_MS 50
/* Silence for this long ends the link: every held key is released. */
#define FBR_TIMEOUT_MS 2500

/* Writes the 5-byte header for a frame. */
void fbr_header(uint8_t out[FBR_HEADER_SIZE], uint8_t type, uint32_t length);
/* Writes a whole FBR_KEY frame; returns its size (8). */
size_t fbr_key_frame(uint8_t out[8], uint16_t code, uint8_t value);
/* Whole mouse frames; each returns its size (9, 9 and 8). */
size_t fbr_mouse_move_frame(uint8_t out[9], int16_t dx, int16_t dy);
size_t fbr_mouse_wheel_frame(uint8_t out[9], int16_t vertical, int16_t horizontal);
size_t fbr_mouse_button_frame(uint8_t out[8], uint16_t button, uint8_t value);

void fbr_put_u16(uint8_t* out, uint16_t value);
void fbr_put_u32(uint8_t* out, uint32_t value);
void fbr_put_u64(uint8_t* out, uint64_t value);
uint16_t fbr_get_u16(const uint8_t* in);
uint32_t fbr_get_u32(const uint8_t* in);
uint64_t fbr_get_u64(const uint8_t* in);

/* Incremental frame decoder. The caller owns the payload buffer, which must
 * hold FBR_MAX_PAYLOAD bytes. */
struct fbr_decoder {
    uint8_t header[FBR_HEADER_SIZE];
    size_t header_have;
    uint8_t* payload;
    uint32_t length;
    uint32_t payload_have;
    int failed;
};

enum fbr_result {
    FBR_NEED_MORE = 0, /* every byte consumed, no complete frame yet */
    FBR_FRAME = 1,     /* a frame is ready: type, payload, length */
    FBR_ERROR = -1,    /* oversized frame: the stream cannot be resynchronized */
};

void fbr_decoder_init(struct fbr_decoder* decoder, uint8_t* payload_buffer);
/* Consumes bytes from data[0..size) until a frame is complete. *used tells
 * how many were consumed; call again with the rest. On FBR_FRAME the frame's
 * type, payload and length stay valid until the next call. */
enum fbr_result fbr_decode(struct fbr_decoder* decoder, const uint8_t* data, size_t size,
                           size_t* used, uint8_t* type, const uint8_t** payload,
                           uint32_t* length);

#ifdef __cplusplus
}
#endif

#endif
