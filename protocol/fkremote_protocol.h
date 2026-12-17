/* FK Remote wire protocol, version 2 (see remote/docs/protocol.md).
 *
 * Plain C11, no dependencies, no allocation: an encoder for single frames and
 * an incremental decoder that a caller feeds with whatever bytes a stream read
 * returned. Shared by the Frame agent and meant to be embeddable in any
 * keyboard that wants to accept remote physical keys (MIT, like the rest of
 * this repository).
 *
 * After the text handshake ("FKREMOTE 2\n" from the client, "OK 2 ...\n" from
 * the server) every message is a frame:
 *
 *   u8  type
 *   u32 length of payload, little endian, at most FKR_MAX_PAYLOAD
 *   payload
 */
#ifndef FKREMOTE_PROTOCOL_H
#define FKREMOTE_PROTOCOL_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define FKR_VERSION 2
#define FKR_HELLO "FKREMOTE 2\n"
#define FKR_HEADER_SIZE 5u
/* A clipboard text of 1 MiB plus its sequence number fits. */
#define FKR_MAX_PAYLOAD (1024u * 1024u + 64u)
/* The longest handshake line either side accepts, newline included. */
#define FKR_MAX_LINE 256u

enum fkr_type {
    /* client -> server: u16 evdev code (LE), u8 value (0 up, 1 down).
     * Never repeats: the receiving side repeats held keys itself. */
    FKR_KEY = 1,
    /* both ways, empty: sent at least every FKR_HEARTBEAT_MS. */
    FKR_HEARTBEAT = 2,
    /* client -> server, empty: release every key and mouse button this
     * client holds. */
    FKR_RELEASE_ALL = 3,
    /* client -> server: i16 dx, i16 dy (LE), relative pointer motion in
     * the PC's pixels after its own acceleration. A receiver may scale it. */
    FKR_MOUSE_MOVE = 4,
    /* client -> server: i16 vertical, i16 horizontal (LE), in 1/120 of a
     * wheel notch; positive is away from the user (up) and right. */
    FKR_MOUSE_WHEEL = 5,
    /* client -> server: u16 evdev button code (BTN_LEFT 0x110 ...), u8 value
     * (0 up, 1 down). */
    FKR_MOUSE_BUTTON = 6,
    /* both ways: u64 sequence (LE), then UTF-8 text without a terminator. */
    FKR_CLIPBOARD = 10,
    /* client -> server: UTF-8 "key=value" lines, each ending in '\n'.
     * Unknown keys are ignored. Known: clipboard=off|to-frame|to-pc|both,
     * layout=<XKB layout> (empty: the Frame's own again). */
    FKR_SETTINGS = 12,
    /* server -> client: a keyboard is open on the Frame (docs/protocol.md):
     * u8 shown, u8 target (enum fkr_target), u8 typing_ok, UTF-8 language. */
    FKR_PANEL = 20,
    /* server -> client: u8 worn, whenever the headset goes on or off. */
    FKR_HEADSET = 21,
    /* server -> client: u8 level (0 info, 1 warning, 2 error), UTF-8 text.
     * Never carries typed text or clipboard contents. */
    FKR_STATUS = 30,
};

enum fkr_target {
    FKR_TARGET_NONE = 0,
    FKR_TARGET_LOCAL = 1,
    FKR_TARGET_STEAM_FIELD = 2,
    FKR_TARGET_STEAM_STREAM = 3,
    FKR_TARGET_MOONLIGHT = 4,
};

#define FKR_HEARTBEAT_MS 500
/* Silence for this long ends the link: every held key is released. */
#define FKR_TIMEOUT_MS 2500

/* Writes the 5-byte header for a frame. */
void fkr_header(uint8_t out[FKR_HEADER_SIZE], uint8_t type, uint32_t length);
/* Writes a whole FKR_KEY frame; returns its size (8). */
size_t fkr_key_frame(uint8_t out[8], uint16_t code, uint8_t value);
/* Whole mouse frames; each returns its size (9, 9 and 8). */
size_t fkr_mouse_move_frame(uint8_t out[9], int16_t dx, int16_t dy);
size_t fkr_mouse_wheel_frame(uint8_t out[9], int16_t vertical, int16_t horizontal);
size_t fkr_mouse_button_frame(uint8_t out[8], uint16_t button, uint8_t value);

void fkr_put_u16(uint8_t* out, uint16_t value);
void fkr_put_u32(uint8_t* out, uint32_t value);
void fkr_put_u64(uint8_t* out, uint64_t value);
uint16_t fkr_get_u16(const uint8_t* in);
uint32_t fkr_get_u32(const uint8_t* in);
uint64_t fkr_get_u64(const uint8_t* in);

/* Incremental frame decoder. The caller owns the payload buffer, which must
 * hold FKR_MAX_PAYLOAD bytes. */
struct fkr_decoder {
    uint8_t header[FKR_HEADER_SIZE];
    size_t header_have;
    uint8_t* payload;
    uint32_t length;
    uint32_t payload_have;
    int failed;
};

enum fkr_result {
    FKR_NEED_MORE = 0, /* every byte consumed, no complete frame yet */
    FKR_FRAME = 1,     /* a frame is ready: type, payload, length */
    FKR_ERROR = -1,    /* oversized frame: the stream cannot be resynchronized */
};

void fkr_decoder_init(struct fkr_decoder* decoder, uint8_t* payload_buffer);
/* Consumes bytes from data[0..size) until a frame is complete. *used tells
 * how many were consumed; call again with the rest. On FKR_FRAME the frame's
 * type, payload and length stay valid until the next call. */
enum fkr_result fkr_decode(struct fkr_decoder* decoder, const uint8_t* data, size_t size,
                           size_t* used, uint8_t* type, const uint8_t** payload,
                           uint32_t* length);

#ifdef __cplusplus
}
#endif

#endif
