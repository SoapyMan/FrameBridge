#include "fkremote_protocol.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int failures;
#define CHECK(condition)                                                                           \
    do {                                                                                           \
        if (!(condition)) {                                                                        \
            fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition);                        \
            ++failures;                                                                            \
        }                                                                                          \
    } while (0)

int main(void) {
    uint8_t* buffer = malloc(FKR_MAX_PAYLOAD);
    struct fkr_decoder decoder;
    fkr_decoder_init(&decoder, buffer);

    /* Two key frames and a heartbeat, fed one byte at a time. */
    uint8_t stream[64];
    size_t size = fkr_key_frame(stream, 30, 1);
    size += fkr_key_frame(stream + size, 30, 0);
    fkr_header(stream + size, FKR_HEARTBEAT, 0);
    size += FKR_HEADER_SIZE;
    int frames = 0;
    for (size_t i = 0; i < size; ++i) {
        size_t used = 0;
        uint8_t type = 0;
        const uint8_t* payload = NULL;
        uint32_t length = 0;
        const enum fkr_result result =
            fkr_decode(&decoder, stream + i, 1, &used, &type, &payload, &length);
        CHECK(used == 1);
        if (result == FKR_FRAME) {
            if (frames < 2) {
                CHECK(type == FKR_KEY && length == 3);
                CHECK(fkr_get_u16(payload) == 30 && payload[2] == (frames == 0 ? 1 : 0));
            } else {
                CHECK(type == FKR_HEARTBEAT && length == 0);
            }
            ++frames;
        }
    }
    CHECK(frames == 3);

    /* The same stream in one call, consumed frame by frame. */
    size_t at = 0;
    frames = 0;
    while (at < size) {
        size_t used = 0;
        uint8_t type = 0;
        const uint8_t* payload = NULL;
        uint32_t length = 0;
        if (fkr_decode(&decoder, stream + at, size - at, &used, &type, &payload, &length) ==
            FKR_FRAME) {
            ++frames;
        }
        at += used;
    }
    CHECK(frames == 3);

    /* Oversized frames fail for good. */
    uint8_t bad[FKR_HEADER_SIZE];
    fkr_header(bad, FKR_CLIPBOARD, FKR_MAX_PAYLOAD + 1);
    size_t used = 0;
    uint8_t type = 0;
    const uint8_t* payload = NULL;
    uint32_t length = 0;
    CHECK(fkr_decode(&decoder, bad, sizeof bad, &used, &type, &payload, &length) == FKR_ERROR);
    CHECK(fkr_decode(&decoder, stream, 1, &used, &type, &payload, &length) == FKR_ERROR);

    /* Mouse frames keep signed values through the unsigned encoding. */
    uint8_t move[9];
    CHECK(fkr_mouse_move_frame(move, -5, 300) == 9);
    CHECK(move[0] == FKR_MOUSE_MOVE && fkr_get_u32(move + 1) == 4);
    CHECK((int16_t)fkr_get_u16(move + 5) == -5 && (int16_t)fkr_get_u16(move + 7) == 300);
    uint8_t button[8];
    CHECK(fkr_mouse_button_frame(button, 0x110, 1) == 8 && fkr_get_u16(button + 5) == 0x110);

    CHECK(fkr_get_u64((const uint8_t*)"\x01\x02\x03\x04\x05\x06\x07\x08") == 0x0807060504030201ull);
    free(buffer);
    if (failures == 0) {
        puts("protocol tests passed");
    }
    return failures != 0;
}
