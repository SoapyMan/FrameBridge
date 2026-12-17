#include "framebridge_protocol.h"

#include <string.h>

void fbr_put_u16(uint8_t* out, uint16_t value) {
    out[0] = (uint8_t)value;
    out[1] = (uint8_t)(value >> 8);
}
void fbr_put_u32(uint8_t* out, uint32_t value) {
    for (int i = 0; i < 4; ++i) {
        out[i] = (uint8_t)(value >> (8 * i));
    }
}
void fbr_put_u64(uint8_t* out, uint64_t value) {
    for (int i = 0; i < 8; ++i) {
        out[i] = (uint8_t)(value >> (8 * i));
    }
}
uint16_t fbr_get_u16(const uint8_t* in) { return (uint16_t)(in[0] | (in[1] << 8)); }
uint32_t fbr_get_u32(const uint8_t* in) {
    uint32_t value = 0;
    for (int i = 3; i >= 0; --i) {
        value = (value << 8) | in[i];
    }
    return value;
}
uint64_t fbr_get_u64(const uint8_t* in) {
    uint64_t value = 0;
    for (int i = 7; i >= 0; --i) {
        value = (value << 8) | in[i];
    }
    return value;
}

void fbr_header(uint8_t out[FBR_HEADER_SIZE], uint8_t type, uint32_t length) {
    out[0] = type;
    fbr_put_u32(out + 1, length);
}

size_t fbr_key_frame(uint8_t out[8], uint16_t code, uint8_t value) {
    fbr_header(out, FBR_KEY, 3);
    fbr_put_u16(out + 5, code);
    out[7] = value;
    return 8;
}

size_t fbr_mouse_move_frame(uint8_t out[9], int16_t dx, int16_t dy) {
    fbr_header(out, FBR_MOUSE_MOVE, 4);
    fbr_put_u16(out + 5, (uint16_t)dx);
    fbr_put_u16(out + 7, (uint16_t)dy);
    return 9;
}

size_t fbr_mouse_wheel_frame(uint8_t out[9], int16_t vertical, int16_t horizontal) {
    fbr_header(out, FBR_MOUSE_WHEEL, 4);
    fbr_put_u16(out + 5, (uint16_t)vertical);
    fbr_put_u16(out + 7, (uint16_t)horizontal);
    return 9;
}

size_t fbr_mouse_button_frame(uint8_t out[8], uint16_t button, uint8_t value) {
    fbr_header(out, FBR_MOUSE_BUTTON, 3);
    fbr_put_u16(out + 5, button);
    out[7] = value;
    return 8;
}

void fbr_decoder_init(struct fbr_decoder* decoder, uint8_t* payload_buffer) {
    memset(decoder, 0, sizeof *decoder);
    decoder->payload = payload_buffer;
}

enum fbr_result fbr_decode(struct fbr_decoder* decoder, const uint8_t* data, size_t size,
                           size_t* used, uint8_t* type, const uint8_t** payload,
                           uint32_t* length) {
    size_t at = 0;
    *used = 0;
    if (decoder->failed) {
        return FBR_ERROR;
    }
    if (decoder->header_have < FBR_HEADER_SIZE) {
        const size_t want = FBR_HEADER_SIZE - decoder->header_have;
        const size_t take = size < want ? size : want;
        memcpy(decoder->header + decoder->header_have, data, take);
        decoder->header_have += take;
        at += take;
        if (decoder->header_have < FBR_HEADER_SIZE) {
            *used = at;
            return FBR_NEED_MORE;
        }
        decoder->length = fbr_get_u32(decoder->header + 1);
        decoder->payload_have = 0;
        if (decoder->length > FBR_MAX_PAYLOAD) {
            decoder->failed = 1;
            *used = at;
            return FBR_ERROR;
        }
    }
    const uint32_t want = decoder->length - decoder->payload_have;
    const size_t rest = size - at;
    const uint32_t take = rest < want ? (uint32_t)rest : want;
    memcpy(decoder->payload + decoder->payload_have, data + at, take);
    decoder->payload_have += take;
    at += take;
    *used = at;
    if (decoder->payload_have < decoder->length) {
        return FBR_NEED_MORE;
    }
    *type = decoder->header[0];
    *payload = decoder->payload;
    *length = decoder->length;
    decoder->header_have = 0; /* the next call starts a new frame */
    return FBR_FRAME;
}
