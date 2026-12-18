# FrameBridge: the PC's keyboard, mouse and clipboard for the Steam Frame

**English** | [Русский](README.ru.md)

Type on the Frame with the PC's physical keyboard, use the PC's mouse there and sync the clipboard between the PC and the Frame. Everything goes through your own SSH key: no port is opened on the Frame and no password is stored anywhere.

Keys reach the Frame through a virtual keyboard (uinput), so every shortcut such as Ctrl+A works. The language follows the Windows layout: while capturing, the agent sets the same layout on the Frame's X servers, and Alt+Shift cycles through the languages installed in Windows. When the headset comes off, keyboard and mouse go back to the PC. When a keyboard opens on the Frame (SteamVR's stock keyboard or the Full Keyboard panel), the helper captures the PC's keyboard by itself and lets it go when that keyboard closes. Full Keyboard stays unmodified: the agent watches it through the public OpenVR API.

## What's inside

```
  protocol/   the protocol in dependency-free C11: can be embedded in any keyboard
  agent/      framebridge-agent for the Frame: keyboard and mouse through uinput, X11 clipboard,
              X layout (setxkbmap), keyboard and headset through OpenVR, session over stdio
  driver/     SteamVR driver for the Frame (recommended): the virtual keyboard and mouse, and a controller
              whose laser the PC's mouse aims
  pc/         FrameBridge for Windows: tray icon, keyboard and mouse capture, clipboard, ssh
  packaging/  the Frame's AppImage and the PC's installer (build.ps1 in frame/ and windows/), icons
  tools/      agent_probe.py: checks the agent from the PC, types nothing
  docs/       protocol.md (wire format), commit_messages.md (commit rules)
  third_party/openvr/  OpenVR 2.15.6 header and its license (BSD); SteamVR supplies the library
```

How it fits together:

```
FrameBridge.exe (tray) ──ssh -T steamos@frame ~/.local/bin/framebridge-agent──► framebridge-agent
     keys (evdev), clipboard,          ⇄  clipboard, status,           ├─ /dev/uinput → Gamescope / KWin
     layout                               Frame keyboard open,      ├─ CLIPBOARD on X :0 and :1
                                          headset on/off            ├─ setxkbmap on X :0 and :1
                                                                    └─ OpenVR: SteamVR keyboard events,
                                                                       org.framekeyboard.panel visibility,
                                                                       headset activity
```

Modularity:
- The agent's mouse sits behind the `MouseSink` interface (`agent/src/mouse_sink.hpp`) and the protocol carries relative motion, so the receiver decides what it moves: the system pointer (`UInputMouse`) or the SteamVR laser of FrameBridge's driver (`LaserMouse`, over the driver's socket `$XDG_RUNTIME_DIR/framebridge-laser.sock`).
- The agent takes keys through the `KeySink` interface (`agent/src/key_sink.hpp`). Another keyboard can speak the same protocol directly: take `protocol/framebridge_protocol.{h,c}`.
- `VrKeyboard` (`agent/src/vr_keyboard.{hpp,cpp}`) watches keyboards opening. It loads SteamVR's `libopenvr_api.so` at run time, so the agent runs without SteamVR and never starts it.
- The clipboard sits behind the `Clipboard` interface (`agent/src/clipboard.hpp`). There is an X11 implementation (Gamescope); a Wayland one can be added for the Desktop mode.

## Installation

### 1. SSH on the Frame (once)

The PC starts the agent on the Frame over SSH, which comes with the Frame's Developer Mode ([Valve's guide](https://partner.steamgames.com/doc/steamhardware/steamframe/setup)):

1. On the Frame: **Steam Settings → System → Enable Developer Mode**.
2. Then either pair from the PC without a password (step 2, "Pair new host"), or, in the **Developer** section that appears, near the bottom: **Set User Password**, the password of the user `steamos`.

The password stays yours: the PC asks for it once, in ssh's own console window, to put its key on the Frame, and then logs in with the key. As the Frame's address, use its host name (**Steam Settings → System → Hostname**, `frame` by default) if your network resolves it, or its IP address from your router.

### 2. FrameBridge on the PC

Run `FrameBridge-<version>-setup.exe`. It installs for the current user without administrator rights and needs no .NET runtime; it can also turn on starting at Windows sign-in. FrameBridge reaches the Frame with Windows' own OpenSSH client; when it's missing, the installer offers to add it (Windows asks for administrator rights).

At the first start "Set up the Frame…" opens (later it's in the tray menu; the helper also offers it when the Frame refuses the key, lacks FrameBridge or has an older one). The window shows four steps with their state: the SSH client in Windows, key login to the Frame, FrameBridge on the Frame (version and driver) and the connection (and whether SteamVR has loaded the driver). Enter the address and press "Set up": it does only what is missing. "Reinstall on the Frame" installs again, "Check" checks again. The helper:

- "Find" next to the address looks for Frames in Developer Mode on the local network (Valve's devkit service `_steamos-devkit._tcp` over mDNS) and fills in the address and user; it runs by itself while no address is set;
- checks the login by key; when it fails, makes a key of its own (`%USERPROFILE%\.ssh\framebridge_rsa`) and puts it on the Frame without a password: on the Frame open **Steam Settings → Developer → Pair new host** and approve the request from `framebridge@<your PC>` there. Valve's devkit service then turns SSH on and adds the key. When that service doesn't answer, a console window opens instead where ssh asks for the Frame's password once to add the key to `~/.ssh/authorized_keys`;
- copies the Frame package to the Frame, installs `~/.local/bin/framebridge-agent` and the SteamVR driver into `~/.local/share/framebridge`, registers the driver (`vrpathreg adddriver`; nothing in SteamVR's or Steam's own folders changes) and deletes the package;
- reconnects and shows whether the connection works.

Restart SteamVR on the Frame so it loads the driver. SteamVR's compositor reads keyboards and mice only when it starts. Without the driver the agent makes its own virtual devices on every connection, and a connection that comes after SteamVR has started (a reconnect, the PC waking up) types nowhere until SteamVR restarts. The driver makes the keyboard and mouse when SteamVR starts and keeps them while it runs; the agent types through it. It also lets the mouse aim a laser at the SteamVR dashboard and overlays, as a controller does.

The agent is not a service and doesn't start by itself: the helper starts it for the length of its SSH session. The helper lives in the tray and reconnects by itself while the Frame sleeps or is out of reach.

Settings are in `%APPDATA%\FrameBridge\settings.json` ("Open settings…" in the menu):

| Key | Default | What it is |
|---|---|---|
| `Host`, `User`, `Port` | empty, `steamos`, `22` | the Frame's address; the helper asks for `Host` when it is empty (also "Frame address…" in the menu) |
| `IdentityFile` | empty | path to the key; empty: OpenSSH's keys and `~/.ssh/config` |
| `SshPath` | `C:\Windows\System32\OpenSSH\ssh.exe` | which ssh to run |
| `AgentCommand` | `~/.local/bin/framebridge-agent` | the command on the Frame |
| `Clipboard` | `Off` | `Off` / `ToFrame` / `ToPc` / `Both` (also in the menu) |
| `CaptureHotkey` | `Ctrl+Alt+F12` | turns keyboard capture on and off |
| `CaptureMouse` | `true` | capture the mouse along with the keyboard (also in the menu) |
| `MouseSensitivity` | `1.0` | multiplier for mouse motion on the Frame |
| `MouseInVr`, `MouseVrHotkey` | `true`, `Ctrl+Alt+F11` | the mouse aims the SteamVR laser where the driver is installed, and the hotkey that switches it (empty for none; also "Mouse in VR" in the menu) |
| `LanguageHotkey` | `alt+shift` | switches language while capturing: `alt+shift` / `ctrl+shift` / `win+space` / `ctrl+space` / `none` (also in the menu) |
| `UiLanguage` | empty | interface language: `en`, `ru` or another one from `languages`; empty: as in Windows (also in the menu) |
| `SyncLayout` | `true` | type on the Frame in the Windows layout (also in the menu) |
| `AutoCapture` | `ExceptStream` | capture when a keyboard opens on the Frame: `ExceptStream` / `Always` / `Off` (also in the menu) |
| `KeepMediaKeysOnPc` | `true` | volume and media keys stay on the PC |
| `CaptureIndicator` | `Overlay` | how capture shows: `Overlay` (banner on screen), `Notification` (Windows notification), `Off` (tray icon only; also in the menu) |
| `IndicatorPosition` | `TopCenter` | where the banner is: `TopCenter`, `BottomCenter`, `TopRight`, `BottomRight` |

Restart the helper after editing the file.

Connection log: `%LOCALAPPDATA%\FrameBridge\framebridge.log`. It holds neither typed keys nor clipboard contents.

### 3. On the Frame alone (optional)

`FrameBridge-<version>-aarch64.AppImage` (the PC installer keeps it in its `frame` folder) installs the same agent and driver from the Frame itself. Opened on the Frame's desktop it shows what is installed, offers "Install or update" and "Remove", and shows the Frame's address; when SSH is off, it points to Developer Mode or turns sshd on from Konsole. In a terminal: `--install`, `--uninstall`, `--status`.

### Building from source

The packages (PowerShell on the PC, key login to the Frame; the Frame builds at idle priority with one job, so VR keeps running smoothly, in a temporary folder that is removed afterwards):

```powershell
.\packaging\frame\build.ps1 -Frame steamos@<frame-ip>   # dist\FrameBridge-<version>-aarch64.AppImage
.\packaging\windows\build.ps1                          # dist\FrameBridge-<version>-setup.exe (.NET 8 SDK, Inno Setup 6)
```

For development, straight onto the Frame, without packages:

```powershell
.\agent\deploy.ps1 -Frame steamos@<frame-ip> -SelfTest
.\driver\deploy.ps1 -Frame steamos@<frame-ip> -Register
dotnet build .\pc\FrameBridge -c Release
```

`-SelfTest` also makes the agent create a virtual keyboard, grab it exclusively and check that a key press arrives; nothing is typed into applications. `-Unregister` takes the driver away again. A `dotnet build` helper needs the .NET 8 Desktop Runtime.

### Interface language

The helper's menu, banner and notifications come in English and Russian. By default the language follows Windows; change it with "Interface language" in the menu. The strings are in `pc/FrameBridge/Languages/<tag>.json`: flat JSON of key → text, where `language.name` is the language's own name. To add a language without rebuilding, put such a file into `%APPDATA%\FrameBridge\languages` (for example `de.json`) and restart the helper. A key missing from a translation shows in English. A file named after a built-in language adds to and overrides its strings.

## Usage

- **Keyboard capture** turns on and off with the hotkey (`Ctrl+Alt+F12`), a left click on the tray icon or the menu. While capturing, the icon is orange and every physical key goes to the Frame: Windows doesn't see them, Win, Alt+Tab and Ctrl+Esc included. Only Ctrl+Alt+Del and Win+L stay with Windows: they are its secure combinations.
- **The mouse** is captured with the keyboard (turn that off with "Capture the mouse too"). The Windows pointer freezes in the middle of the screen while motion, buttons (side ones included) and the wheel go to the Frame. When capture ends, the pointer goes back where it was. While the mouse is captured the tray icon can't be clicked: end capture with the hotkey.
- On the Frame the mouse moves the system pointer: in the Desktop mode, in a stream and in 2D applications. With the laser driver installed (step 3) and "Mouse in VR" on (`Ctrl+Alt+F11` switches it, capturing or not) it aims a laser instead: the first motion shows it where you look, motion turns it, the left, right and middle buttons click, the wheel scrolls, and the side (back) button shows and hides the dashboard, even when it is hidden and no laser shows. The laser is SteamVR's treadmill, not a hand, so the real controllers keep both hands; it takes the dashboard's pointer from them by itself and never clicks while doing so. When it goes (capture off), press a controller's trigger to take the pointer back. The dashboard moves dragged windows and the theater screen by your gaze, not by the laser, and windows in the VR space can't be dragged with it; after a drag that turned your head, the laser points where you look.
- If the mouse is too fast or too slow on the Frame (Windows and the Frame each add their own acceleration), change `MouseSensitivity`.
- While capturing, a banner "The keyboard types on the Frame" stays on the screen with the mouse pointer, with a hint on how to get the keyboard back. It takes no focus and lets mouse clicks through. When capture ends, "The keyboard is back on the PC" shows for a second, and "Lost the Frame" when the connection drops. Instead of the banner you can choose a Windows notification or the tray icon only ("Show capture" in the menu).
- Capture ends by itself when the connection to the Frame is lost, when Windows locks or switches user, and when the helper exits. Each time the Frame is told to release every key.
- Keys typed by software (Steam streaming, or Apollo/Sunshine for the Frame, for example) are never captured, so nothing loops.
- The Frame repeats held keys by itself; the PC sends no auto-repeat.

**Capture when a keyboard opens on the Frame** (the menu of that name):
- *Yes, except over a stream* (default): when SteamVR's stock keyboard or the Full Keyboard panel opens on the Frame, only the PC's keyboard is captured (the mouse stays on the PC); when it closes, capture ends. A keyboard opened for a Steam stream from the PC is skipped: there the PC types itself.
- *Always*: the same, streams included.
- *No, hotkey only*: no automatic capture.
- A capture started by hand doesn't end when the Frame's keyboard closes.
- The agent learns about the stock keyboard from SteamVR's global events and about Full Keyboard from the visibility of its overlay `org.framekeyboard.panel`. Full Keyboard in replacement mode closes the stock keyboard right after it opens, so the agent reports a close only after 0.3 s, and capture doesn't flicker. The agent reads no keyboard text.

**Language on the Frame** (the menu of that name):
- *Same as the Windows layout* (on by default): while capturing, the Frame types in the layout of the active Windows window. The agent sets it on the Frame's X servers (`setxkbmap` on `:0` and `:1`), so Cyrillic and other languages come from the physical keys and shortcuts such as Ctrl+A work as usual.
- While the keyboard is captured, Windows doesn't see Alt+Shift, so the helper catches it and cycles through the languages installed in Windows. Alt and Shift themselves still go to the Frame. The combination can be changed in the menu: Ctrl+Shift, Win+Space or Ctrl+Space (with the last two the Space doesn't reach the Frame). The current language shows on the banner and in the status line.
- When capture ends, the agent gives the Frame its own layout back (as it also does when the connection drops), and the PC window switches to the language last typed in.
- While capturing with a language other than English, Full Keyboard typed with lasers gives that language's characters too: it types through the same layout.

**Headset off.** The agent watches the headset's activity in SteamVR: the headset is off as soon as SteamVR no longer sees a user wearing it (activity level `Idle`, right after taking it off on the Frame). The helper then releases keyboard and mouse and shows "Headset off". While the headset is off, a keyboard opening on the Frame doesn't start capture; the hotkey still works.

- You can check that the events arrive without the helper: `ssh steamos@<frame-ip> '~/.local/bin/framebridge-agent --watch-vr-keyboard 60'` prints keyboards opening and closing and the headset's activity changes for a minute.

**Clipboard** (the "Clipboard" menu):
- *PC → Frame*: what you copy on the PC becomes the Frame's clipboard at once, both in Steam (`:0`) and in applications (`:1`).
- *Frame → PC*: what you copy in an application on the Frame lands in the PC's clipboard. Full Keyboard's own transient writes (character-by-character input over Moonlight, dictation pastes) are skipped.
- Copies that password managers mark as private (`ExcludeClipboardContentFromMonitorProcessing` and the like) never go to the Frame.
- While syncing to the PC is off, the agent doesn't read the Frame's clipboard at all.
- Text only, up to 1 MiB. The Desktop mode's clipboard isn't supported yet.
- Text from the PC stays in the Frame's clipboard while the SSH session lives (that is, while the helper runs) or until something else is copied on the Frame.

## Checking without typing

```powershell
python .\tools\agent_probe.py steamos@<frame-ip>
```

The script starts two agents with `--keys none` (keys go nowhere), sends key presses and checks the clipboard round trip. This **overwrites the Frame's clipboard once**.

## Uninstalling

On the Frame: open the AppImage and choose "Remove" (or run it with `--uninstall`), or from the source tree:

```powershell
ssh steamos@<frame-ip> rm ~/.local/bin/framebridge-agent
.\driver\deploy.ps1 -Frame steamos@<frame-ip> -Unregister
```

On the PC: remove FrameBridge in Windows' installed apps; it then asks whether to delete the settings (`%APPDATA%\FrameBridge`) and the log (`%LOCALAPPDATA%\FrameBridge`) too. For a `dotnet build` helper, turn autostart off in the menu, exit it and delete those folders yourself. The key `%USERPROFILE%\.ssh\framebridge_rsa` stays: delete it too, and its line in the Frame's `~/.ssh/authorized_keys`, if you no longer need it.
