// What framebridge-input and FrameBridge say to each other over a local
// SOCK_SEQPACKET socket: each packet is one struct fbi_message. The program's
// side is pc/FrameBridge.Linux/InputService.cs.
#pragma once

#include <stdint.h>

#define FBI_VERSION 1
#define FBI_SOCKET "/run/framebridge-input.sock"
// A program that captures and is silent this long has hung: everything is
// given back.
#define FBI_SILENCE_MS 2500

struct fbi_message {
    uint32_t type;
    int32_t a, b, c;
};

enum { // from the program
    FBI_WATCH = 1,  // a: FBI_CTRL…, b: evdev code. Tell when it's pressed; b = 0 forgets all
    FBI_CAPTURE,    // a: FBI_KEYBOARD | FBI_POINTER, 0 gives them back
    FBI_ALIVE,      // proof of life
    FBI_RETURN,     // a: evdev code of a volume or media key, b: down. For the desktop after all
};

enum { // from the service
    FBI_HELLO = 101, // a: FBI_VERSION
    FBI_HOTKEY,      // a, b: as watched
    FBI_CAPTURED,    // a: what is captured now, b: FBI_REASON
    FBI_KEY,         // a: evdev code, b: down
    FBI_MOTION,      // a, b: right and down, 1/256 of a pixel
    FBI_BUTTON,      // a: evdev code, b: down
    FBI_WHEEL,       // a: up, b: right, 120 for a step
};

enum { FBI_CTRL = 1, FBI_ALT = 2, FBI_SHIFT = 4, FBI_SUPER = 8 };
enum { FBI_KEYBOARD = 1, FBI_POINTER = 2 };

enum { // why capture is what it is
    FBI_ASKED = 0,
    FBI_LOCKED = 1,   // the screen is locked, or another user is at the computer
    FBI_SILENT = 2,   // the program was silent for too long
    FBI_NO_DEVICE = 3,
};
