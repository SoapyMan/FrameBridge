#include "fkremote_protocol.h"

#include <string.h>

void fkr_put_u16(uint8_t* out, uint16_t value) {
    out[0] = (uint8_t)value;
    out[1] = (uint8_t)(value >> 8);
}
void fkr_put_u32(uint8_t* out, uint32_t value) {
    for (int i = 0; i < 4; ++i) {
        out[i] = (uint8_t)(value >> (8 * i));
    }
}
void fkr_put_u64(uint8_t* out, uint64_t value) {
    for (int i = 0; i < 8; ++i) {
        out[i] = (uint8_t)(value >> (8 * i));
    }
}
uint16_t fkr_get_u16(const uint8_t* in) { return (uint16_t)(in[0] | (in[1] << 8)); }
uint32_t fkr_get_u32(const uint8_t* in) {
    uint32_t value = 0;
    for (int i = 3; i >= 0; --i) {
        value = (value << 8) | in[i];
    }
    return value;
}
uint64_t fkr_get_u64(const uint8_t* in) {
    uint64_t value = 0;
    for (int i = 7; i >= 0; --i) {
        value = (value << 8) | in[i];
    }
    return value;
}

void fkr_header(uint8_t out[FKR_HEADER_SIZE], uint8_t type, uint32_t length) {
    out[0] = type;
    fkr_put_u32(out + 1, length);
}

size_t fkr_key_frame(uint8_t out[8], uint16_t code, uint8_t value) {
    fkr_header(out, FKR_KEY, 3);
    fkr_put_u16(out + 5, code);
    out[7] = value;
    return 8;
}

size_t fkr_mouse_move_frame(uint8_t out[9], int16_t dx, int16_t dy) {
    fkr_header(out, FKR_MOUSE_MOVE, 4);
    fkr_put_u16(out + 5, (uint16_t)dx);
    fkr_put_u16(out + 7, (uint16_t)dy);
    return 9;
}

size_t fkr_mouse_wheel_frame(uint8_t out[9], int16_t vertical, int16_t horizontal) {
    fkr_header(out, FKR_MOUSE_WHEEL, 4);
    fkr_put_u16(out + 5, (uint16_t)vertical);
    fkr_put_u16(out + 7, (uint16_t)horizontal);
    return 9;
}

size_t fkr_mouse_button_frame(uint8_t out[8], uint16_t button, uint8_t value) {
    fkr_header(out, FKR_MOUSE_BUTTON, 3);
    fkr_put_u16(out + 5, button);
    out[7] = value;
    return 8;
}

void fkr_decoder_init(struct fkr_decoder* decoder, uint8_t* payload_buffer) {
    memset(decoder, 0, sizeof *decoder);
    decoder->payload = payload_buffer;
}

enum fkr_result fkr_decode(struct fkr_decoder* decoder, const uint8_t* data, size_t size,
                           size_t* used, uint8_t* type, const uint8_t** payload,
                           uint32_t* length) {
    size_t at = 0;
    *used = 0;
    if (decoder->failed) {
        return FKR_ERROR;
    }
    if (decoder->header_have < FKR_HEADER_SIZE) {
        const size_t want = FKR_HEADER_SIZE - decoder->header_have;
        const size_t take = size < want ? size : want;
        memcpy(decoder->header + decoder->header_have, data, take);
        decoder->header_have += take;
        at += take;
        if (decoder->header_have < FKR_HEADER_SIZE) {
            *used = at;
            return FKR_NEED_MORE;
        }
        decoder->length = fkr_get_u32(decoder->header + 1);
        decoder->payload_have = 0;
        if (decoder->length > FKR_MAX_PAYLOAD) {
            decoder->failed = 1;
            *used = at;
            return FKR_ERROR;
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
        return FKR_NEED_MORE;
    }
    *type = decoder->header[0];
    *payload = decoder->payload;
    *length = decoder->length;
    decoder->header_have = 0; /* the next call starts a new frame */
    return FKR_FRAME;
}
