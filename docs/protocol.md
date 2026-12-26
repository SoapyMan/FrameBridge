# FrameBridge protocol, version 2

A byte stream between a client (the PC helper) and a server (the Frame agent, or a keyboard that embeds `protocol/framebridge_protocol.{h,c}`). The transport is any reliable ordered stream; FrameBridge uses the stdin/stdout of `ssh -T host framebridge-agent`, so there is no listening port.

## Handshake

1. Client sends the line `FRAMEBRIDGE 2\n`.
2. Server answers one line: `OK 2 <name> <version> [key=value ...]\n`, for example `OK 2 framebridge-agent 0.1.0 keys=uinput clipboard=x11`, or `ERR <code>\n` and closes.

Lines are at most 256 bytes. Everything after the handshake is frames.

## Frames

```
u8  type
u32 payload length, little endian, at most 1 MiB + 64
    payload
```

A frame longer than the limit is a fatal error: the receiver closes the stream.

| Type | Name | Direction | Payload |
|---|---|---|---|
| 1 | KEY | client → server | `u16` Linux evdev key code (LE), `u8` value: 0 release, 1 press |
| 2 | HEARTBEAT | both | empty |
| 3 | RELEASE_ALL | client → server | empty: release every key and mouse button |
| 4 | MOUSE_MOVE | client → server | `i16` dx, `i16` dy (LE): relative motion in the PC's pixels, after the PC's acceleration |
| 5 | MOUSE_WHEEL | client → server | `i16` vertical, `i16` horizontal (LE), in 1/120 of a notch; positive is up/away and right |
| 6 | MOUSE_BUTTON | client → server | `u16` evdev button (`BTN_LEFT` 0x110 … `BTN_TASK` 0x117), `u8` value: 0 release, 1 press |
| 10 | CLIPBOARD | both | `u64` sequence (LE), then UTF-8 text, no terminator |
| 12 | SETTINGS | client → server | UTF-8 `key=value\n` lines |
| 13 | BANNER | client → server | `u16` width, `u16` height, then width × height RGBA pixels, rows top first: shown in VR in front of the wearer until the next BANNER; empty: hide it |
| 14 | SCREENSHOT | client → server | `u8` camera: 1 keeps the room the cameras show, 0 puts black in its place |
| 15 | BATTERY_BANNER | client → server | `u8` 1 (first warning) or 2 (nearly empty), then a picture as in BANNER |
| 16 | SLEEP | client → server | empty: sleep now |
| 20 | PANEL | server → client | `u8` shown, `u8` target, `u8` typing possible, UTF-8 language short name (may be empty) |
| 21 | HEADSET | server → client | `u8` worn, `u8` controllers on |
| 22 | PICTURE | server → client | `u32` size of the whole PNG, `u32` offset of this part (LE), then the part; size 0: no picture |
| 23 | BATTERY | server → client | `u8` percent, `u8` state (0 discharging, 1 charging, 2 full), `u8` external power connected |
| 30 | STATUS | server → client | `u8` level (0 info, 1 warning, 2 error), UTF-8 text |

Receivers ignore unknown types and unknown settings keys.

## Rules

- **Keys** are evdev codes (`KEY_A` = 30, `KEY_LEFTSHIFT` = 42 ...), never Windows scan codes or virtual keys and never a keyboard's logical key IDs. The client sends no auto-repeat: the server, or the compositor behind it, repeats held keys.
- **Mouse** motion is relative, so a receiver decides what it moves: the agent moves a system pointer through a virtual mouse, or, with FrameBridge's SteamVR driver listening, turns that driver's laser (the driver's own socket, not this protocol). With the driver, keys and the system pointer also go through its devices, which outlive agent sessions. The agent creates its mouse device on the first mouse frame only.
- **Liveness:** each side sends something at least every 500 ms (a HEARTBEAT when idle). While the setting `captured` is `1` the server does so every 50 ms: that keeps its Wi-Fi out of power save, which otherwise holds a key back for about 30 ms, at times over 100. A server that hears nothing for 2.5 s releases every key the client holds and keeps the session, and after 30 s of silence it ends the session; a client that hears nothing for 2.5 s drops the link and reconnects.
- **Release paths:** the server releases every held key on RELEASE_ALL, on silence, on end of stream and on exit. The client sends RELEASE_ALL whenever it stops capturing.
- **Clipboard:** sent only in the directions the client's `clipboard` setting allows (`off`, `to-frame`, `to-pc`, `both`; default `off`). With `to-pc`/`both` off the server does not read the clipboard at all. Neither side sends back text it just received. Contents are never logged.
- **Settings** known in version 2: `clipboard`; `layout`, an XKB layout name (`us`, `ru`, `de(nodeadkeys)`) that the agent sets on the Frame's X servers `:0` and `:1` so keys type that language, or empty for the Frame's own layout again. The agent also puts back the Frame's own layout when the session ends. `mouse`: `laser` (the default) aims FrameBridge's SteamVR laser where its driver listens, `pointer` moves the system pointer; the change takes effect with the next mouse frame. `mouse_captured`: `1` when the PC's mouse has just been captured for the Frame (the laser then shows where the wearer looks at once, also after a `mouse` change), `0` when it has been let go; RELEASE_ALL lets it go too. `claim`: sent before a capture starts, as several PCs may be connected, each to an agent of its own: `now` takes the Frame from whichever of them captured before, `if-free` (a capture nobody asked for by hand) only when none does. When the headset goes on, several PCs send `if-free` at once; the one that last sent `now` then gets the Frame even if another was faster by up to 2 s. The agent whose client lost it or didn't get it releases everything, drops that client's input until it sends `captured=0`, and tells it by a STATUS `capture: taken`, upon which the client ends its capture. While it is captured, the laser also follows the gaze for 2 s after the headset goes on, until the first mouse frame.
- **HEADSET** is sent when SteamVR's activity level for the headset starts or stops showing user interaction; Idle, which the Frame reports as soon as the headset comes off, counts as off. The client releases its capture when the headset comes off. The second byte says whether a motion controller was on at that moment, FrameBridge's own laser aside, so that the client can capture when the headset goes on without controllers; agents before 0.7.0 leave it out.
- **BATTERY** is the Frame's own battery, sent at the start of a session and whenever one of its values changes (the agent looks every 5 s). Discharging with external power connected means that the charger gives less than the Frame uses. Not sent where there is no battery; agents before 0.8.0 never send it.
- **BATTERY_BANNER** pictures and the settings `battery_notify` (`1` or `0`) and `battery_low` (the first warning's percentage) are kept on the Frame, in `~/.local/share/framebridge/battery`. `framebridge-agent --watch-battery`, which runs there while SteamVR does, shows them in VR by itself, also without a client: at `battery_low` percent and again at 10% (5% if `battery_low` is 10 or less), or when the headset next goes on. The client sends them at every connection and when they change.
- **SLEEP** is passed on to that same `--watch-battery` process, as logind lets the user's services suspend the Frame but not a session over SSH. Ignored while the headset is on. The setting `sleep_minutes` (0: never) makes it do so by itself once the headset has been off, in standby and on battery for that long, unless data is flowing or another SSH connection is in use.
- **SCREENSHOT** asks for one picture of what the wearer sees (one eye, as SteamVR's own mono screenshot); the server answers with PICTURE frames in order, other frames in between, or with a size of 0 when SteamVR gives none. A SCREENSHOT while one is being taken is ignored. The picture is kept only in the Frame's memory (`$XDG_RUNTIME_DIR`) until it is read. Without the camera view, the agent shows a black overlay far behind everything while the picture is taken; with a VR application running it leaves that out, as it would cover the application.
- **PANEL** says whether a keyboard is open on the Frame, so the client can capture its keyboard meanwhile; keys still go where KEY frames always go. The agent sends one when SteamVR's keyboard opens or closes or Full Keyboard's panel (`org.framekeyboard.panel`) shows or hides, telling a close only after 0.3 s so that Full Keyboard replacing SteamVR's keyboard reads as one opening. Shown and typing are equal there and the language is empty.
- **PANEL targets:** 0 none, 1 local window, 2 Steam field, 3 Steam stream, 4 Moonlight. The agent sends 3 for a keyboard opened for `steamlink*`, 2 for `valve.steam.gamepadui*`, otherwise 1.
- STATUS text never contains typed keys or clipboard contents.
- STATUS `console: away <n>` says that the Frame shows another text console than the user's, number `n`, so keys reach nothing; `console: back` follows when it is shown again. The agent drops Ctrl+Alt+F1…F12 unless the console is away.
