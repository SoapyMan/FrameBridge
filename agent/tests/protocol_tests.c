#include "framebridge_protocol.h"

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
    uint8_t* buffer = malloc(FBR_MAX_PAYLOAD);
    struct fbr_decoder decoder;
    fbr_decoder_init(&decoder, buffer);

    /* Two key frames and a heartbeat, fed one byte at a time. */
    uint8_t stream[64];
    size_t size = fbr_key_frame(stream, 30, 1);
    size += fbr_key_frame(stream + size, 30, 0);
    fbr_header(stream + size, FBR_HEARTBEAT, 0);
    size += FBR_HEADER_SIZE;
    int frames = 0;
    for (size_t i = 0; i < size; ++i) {
        size_t used = 0;
        uint8_t type = 0;
        const uint8_t* payload = NULL;
        uint32_t length = 0;
        const enum fbr_result result =
            fbr_decode(&decoder, stream + i, 1, &used, &type, &payload, &length);
        CHECK(used == 1);
        if (result == FBR_FRAME) {
            if (frames < 2) {
                CHECK(type == FBR_KEY && length == 3);
                CHECK(fbr_get_u16(payload) == 30 && payload[2] == (frames == 0 ? 1 : 0));
            } else {
                CHECK(type == FBR_HEARTBEAT && length == 0);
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
        if (fbr_decode(&decoder, stream + at, size - at, &used, &type, &payload, &length) ==
            FBR_FRAME) {
            ++frames;
        }
        at += used;
    }
    CHECK(frames == 3);

    /* Oversized frames fail for good. */
    uint8_t bad[FBR_HEADER_SIZE];
    fbr_header(bad, FBR_CLIPBOARD, FBR_MAX_PAYLOAD + 1);
    size_t used = 0;
    uint8_t type = 0;
    const uint8_t* payload = NULL;
    uint32_t length = 0;
    CHECK(fbr_decode(&decoder, bad, sizeof bad, &used, &type, &payload, &length) == FBR_ERROR);
    CHECK(fbr_decode(&decoder, stream, 1, &used, &type, &payload, &length) == FBR_ERROR);

    /* Mouse frames keep signed values through the unsigned encoding. */
    uint8_t move[9];
    CHECK(fbr_mouse_move_frame(move, -5, 300) == 9);
    CHECK(move[0] == FBR_MOUSE_MOVE && fbr_get_u32(move + 1) == 4);
    CHECK((int16_t)fbr_get_u16(move + 5) == -5 && (int16_t)fbr_get_u16(move + 7) == 300);
    uint8_t button[8];
    CHECK(fbr_mouse_button_frame(button, 0x110, 1) == 8 && fbr_get_u16(button + 5) == 0x110);

    CHECK(fbr_get_u64((const uint8_t*)"\x01\x02\x03\x04\x05\x06\x07\x08") == 0x0807060504030201ull);
    free(buffer);
    if (failures == 0) {
        puts("protocol tests passed");
    }
    return failures != 0;
}
