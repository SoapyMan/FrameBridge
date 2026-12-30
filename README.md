# FrameBridge

**English** | [Русский](README.ru.md)

The PC's keyboard, mouse and clipboard for the Steam Frame. Type on the Frame with your physical keyboard, point at the SteamVR dashboard with your mouse, and copy and paste between the PC and the headset.

- **Keyboard.** Every key and shortcut works, Ctrl+A and Alt+Tab included. The Frame types in the language of your Windows layout, and Alt+Shift switches it.
- **Mouse.** In VR the mouse aims a laser at the dashboard and overlays, like a controller; on the desktop, in a stream or in 2D apps it moves the pointer. The side button opens and closes the dashboard.
- **Clipboard.** Text copied on the PC can be pasted on the Frame and back, in either direction or both.
- **Hands-free.** When a keyboard opens on the Frame (SteamVR's own or the Full Keyboard panel), the PC keyboard switches to the Frame by itself and comes back when it closes. Taking the headset off gives keyboard and mouse back to the PC.
- **Private.** It connects over SSH with a key of its own: no port is opened on the Frame, no password is stored, and typed keys and clipboard contents are never logged.

## Contents

- [What you need](#what-you-need)
- [Installation](#installation)
- [Usage](#usage)
- [Settings](#settings)
- [FrameBridge on Linux](#framebridge-on-linux)
- [If something doesn't work](#if-something-doesnt-work)
- [Uninstalling](#uninstalling)
- [For developers](#for-developers)
- [Credits and license](#credits-and-license)

## What you need

- Windows 10 or 11 on the PC, or [Linux](#framebridge-on-linux) with systemd; x64.
- A Steam Frame in Developer Mode, on the same network as the PC.
- The FrameBridge installer from the [releases page](https://github.com/SoapyMan/FrameBridge/releases): `FrameBridge-<version>-setup.exe`, or the `.rpm` or `.deb` for Linux. Each carries what the Frame needs as well.

## Installation

1. **Turn on Developer Mode on the Frame:** Steam Settings → System → Enable Developer Mode ([Valve's guide](https://partner.steamgames.com/doc/steamhardware/steamframe/setup)). It lets the PC reach the Frame over SSH.
2. **Install FrameBridge on the PC:** run `FrameBridge-<version>-setup.exe`. It installs for the current user, needs no administrator rights or .NET runtime, and can start FrameBridge when you sign in to Windows. If Windows' OpenSSH client is missing, it offers to add it.
3. **Set up the Frame.** At the first start the "Set up the Frame…" window opens (later it's in the tray menu) and looks for your Frame on the network. Press "Set up". When it asks, open **Steam Settings → Developer → Pair new host** on the Frame and approve the request from `framebridge@<your PC>` in the headset. FrameBridge then installs its part on the Frame and checks the connection.
4. **Let SteamVR restart.** It loads FrameBridge's driver when it starts, so the window offers to restart it on the Frame: the picture in the headset goes away for a few seconds and apps running in VR close. Answer "No" to restart it yourself later.

The window shows each step with its state: the SSH client in Windows, key login to the Frame, FrameBridge on the Frame and the connection. "Set up" only does what's missing, "Reinstall on the Frame" installs again and "Check" checks again. FrameBridge also offers the window by itself when the Frame refuses its key, lacks FrameBridge or has an older version, so an update on the PC carries over to the Frame.

<details>
<summary>Other ways to connect</summary>

- **A password instead of pairing.** On the Frame, in the Developer section: Set User Password (the user is `steamos`). If pairing doesn't work, FrameBridge opens a console window where ssh asks for that password once to put its key on the Frame. FrameBridge never sees the password.
- **The address by hand.** "Find" only sees Frames in Developer Mode on the same network. Otherwise type the Frame's IP address from your router, or its name (Steam Settings → System → Hostname) if your network resolves it. A typed address is used as it is, while a Frame found with "Find" is looked for again at every connection, so a new address from the router changes nothing.
- **Install from the Frame itself.** `FrameBridge-<version>-aarch64.AppImage` (on the releases page, and in the installer's `frame` folder) installs the same agent and driver. Opened on the Frame's desktop it shows what's installed, offers "Install or update" and "Remove", and shows the Frame's address; in a terminal it takes `--install`, `--uninstall` and `--status`.

</details>

**Developer Mode stays on** while you use FrameBridge: it reaches the Frame through it. Developer Mode also lets devices on your network in over SSH (with a paired key or the password, if you set one), adb and remote desktop, so keep the Frame on networks you trust and choose a strong password if you set one.

What ends up on the Frame: `~/.local/bin/framebridge-agent`, its user service `framebridge-battery` in `~/.config/systemd/user`, and the SteamVR driver in `~/.local/share/framebridge`, registered with SteamVR through `vrpathreg`. Nothing in SteamVR's or Steam's own folders changes, and nothing runs as root. The PC starts the agent for the length of its SSH session; the service runs while SteamVR does, shows the [battery warnings](#battery) and puts the Frame to sleep.

## Usage

FrameBridge lives in the tray. Its icon, a headset, is grey without a connection, blue when connected and orange while the keyboard types on the Frame; the number on it is the Frame's battery in percent. The tray menu turns capture and "Mouse in VR" on and off; everything else is in "Settings…".

| Keys | What they do |
|---|---|
| `Ctrl+Alt+F12` | the keyboard (and mouse) to the Frame and back; also "Type on the Frame" in the tray menu, which either mouse button opens |
| `Ctrl+Alt+F11` | "Mouse in VR" on and off: the laser or the Frame's pointer |
| `Print Screen` | a picture of what you see in the headset, while capturing; with `Shift`, the other way about the room |
| `Alt+Shift` | the next Windows language, while the keyboard is on the Frame |
| the mouse's side (back) button | opens and closes the dashboard, with "Mouse in VR" on |

### Keyboard

- While capturing, every key goes to the Frame and Windows sees none of them, Win, Alt+Tab and Ctrl+Esc included. Only Ctrl+Alt+Del and Win+L stay with Windows. Volume and media keys stay on the PC. Ctrl+Alt+F1…F12 goes nowhere: on the Frame it would switch to a text console and leave SteamOS without a keyboard.
- A banner "The keyboard types on the Frame" stays on the screen with a hint on how to get the keyboard back. It takes no focus and lets clicks through. "Show capture" in the settings switches it to a Windows notification or the tray icon only.
- In the headset the same banner shows for two seconds below your gaze: with an orange stripe when capture starts or the language changes, a green one when the keyboard goes back to the PC and a blue one when "Mouse in VR" is switched. "Also in the headset" in the settings turns it off.
- The Frame repeats held keys by itself. Keys typed by software (Steam streaming, Apollo or Sunshine) are never captured, so nothing loops.
- Capture ends by itself when the connection is lost, when Windows locks or switches user, when the headset comes off and when FrameBridge exits. Each time the Frame is told to release every key.
- With several PCs connected to the Frame, the one where you pressed the hotkey last has it, also when you next put the headset on; the other gives its keyboard and mouse back and says so. A capture that starts by itself never takes the Frame from another PC, and none starts on a locked one.

### Language

- With "Type on the Frame in the Windows layout's language" (on by default) the Frame types in the layout of the active Windows window, so Cyrillic and other languages come from the physical keys, and shortcuts such as Ctrl+A work as usual.
- While capturing, Windows doesn't see Alt+Shift, so FrameBridge catches it and cycles through the languages installed in Windows; Alt and Shift themselves still reach the Frame. Ctrl+Shift, Win+Space or Ctrl+Space can be chosen instead under "Language while capturing". The current language shows on the banner.
- When capture ends, the Frame gets its own layout back, and the Windows window switches to the language last typed in.
- While capturing, Full Keyboard typed with lasers gives the chosen language's characters too.

### Mouse

- The mouse is captured with the keyboard; "Capture the mouse too" in the settings turns that off. The Windows pointer stays put while motion, buttons and the wheel go to the Frame, and it returns where it was when capture ends.
- **"Mouse in VR" on:** the mouse aims a laser. Every capture starts this way. It shows up where you look when capture starts and when "Mouse in VR" is turned on, and follows your gaze for the first two seconds after the headset goes on, until you move the mouse; the left, right and middle buttons click, the wheel scrolls, and the side button opens the dashboard even when it is hidden. The laser takes the dashboard's pointer from the controllers by itself, and a controller's trigger takes it back. The real controllers keep both hands.
- **"Mouse in VR" off:** the mouse moves the Frame's pointer, for the desktop, a stream or 2D apps. Turn it off while capturing, with `Ctrl+Alt+F11`; it stays off until the next capture. If the pointer is nowhere to be seen, end capture and start it again: the laser is back.
- The dashboard drags windows and the theater screen by your gaze, not by the laser, and windows in VR space can't be dragged with it. After such a drag the laser points where you look.
- If the mouse feels too fast or too slow, change "Sensitivity" in the settings.

### Capture when a keyboard opens on the Frame

The setting of that name:
- **Yes, except over a stream** (default): when SteamVR's keyboard or Full Keyboard opens on the Frame, the PC keyboard (not the mouse) goes to the Frame, and it comes back when that keyboard closes. A keyboard opened for a Steam stream from this PC is skipped: there the PC types itself.
- **Always**: the same, streams included.
- **No, hotkey only.**

A capture started by hand doesn't end when the Frame's keyboard closes. While the headset is off, a keyboard opening doesn't start capture.

### Capture when the headset goes on

"Capture when the headset goes on" in the settings takes the keyboard and mouse as soon as you put the headset on, as the hotkey does:
- **No** (default).
- **When the controllers are off**: only if no controller is on at that moment.
- **Always.**

The hotkey still gives them back, and taking the headset off does too.

### Pictures from the headset

While capturing, Print Screen takes a picture of what you see in the headset: one eye, 1920×1080. "Print Screen while capturing" in the settings says where it goes:
- **Picture to the clipboard** (default): the PC's clipboard.
- **Picture to a file**: a PNG in `Pictures\FrameBridge`.
- **Picture to the clipboard and a file**: both.
- **Goes to the Frame as a key**: Print Screen is an ordinary key again.

"With the room from the cameras" (on by default) keeps the room you see behind the windows; off, it is black in the picture, and for a moment in the headset too. Shift+Print Screen takes the other kind. A running VR game is always in the picture as it is.

### Battery

The number on the tray icon is the Frame's charge in percent: white, yellow from the first warning on, red when nearly empty, green while charging. It is also in the icon's tooltip and at the top of the menu. Without a connection the icon has no number, and the tooltip and the menu keep the last known charge and its time.

"Notify about the battery" (on by default) shows a Windows notification:
- at "First warning at", a slider from 10% to 50% (20% by default), and once more at 10% (at 5% if the slider is at 10%);
- when the Frame is charged;
- when it loses charge although it is plugged in.

The low battery warnings show in the headset too, for 5 seconds, or as soon as you put it on. The Frame shows them by itself, so they also work while the PC is off or FrameBridge isn't running there. It uses the settings from the last connection. The warning about losing charge while plugged in comes from the PC, and shows in the headset only while capturing.

"Put the Frame to sleep when the headset is off and on battery" (on by default) does so after "Sleep after", 5 to 60 minutes (15 by default). SteamOS has such a setting too, but on the Frame it did nothing in our tests. The Frame does this by itself, also without the PC. It stays awake while it is charging, downloading or in use over another SSH connection. Its power button wakes it. "Put the Frame to sleep" in the tray menu does it at once; it is available while the headset is off.

"Remind me when the headset is off for … minutes but awake" (on by default) tells you once that a headset you took off is still running on its battery: 5 minutes after it should have gone to sleep, or after 10 minutes if automatic sleep is off.

### SteamVR streaming

While SteamVR runs on the PC and streams to the Frame, it sends the PC's sound to the headset, also when the headset is off. "Play sound on the PC while the headset is off" (off by default) brings it back to the output the PC used before SteamVR when you take the headset off, and to the headset when you put it on again. An output you choose yourself meanwhile stays. FrameBridge remembers that output when it sees it, so the first time turn the setting on before starting SteamVR. An app that chooses its output only once, when it starts, may not follow. Windows only.

### Clipboard

The "Clipboard" setting: "Both ways" (default), "PC → Frame only", "Frame → PC only" or "Don't sync".
- Text copied on the PC becomes the Frame's clipboard at once, for Steam, for apps and on the Desktop. Text copied in an app or on the Desktop lands on the PC.
- Copies that password managers mark as private never go to the Frame, nor from the Desktop to the PC. While syncing to the PC is off, the Frame's clipboard isn't read at all.
- Text only, up to 1 MiB.

## Settings

"Settings…" in the tray menu opens the settings window. A change there applies at once; a hotkey is set by clicking its field and pressing the keys. The settings are kept in `%APPDATA%\FrameBridge\settings.json` ("Settings file…"); restart FrameBridge after editing that file by hand.

| Key | Default | What it is |
|---|---|---|
| `Host`, `User`, `Port` | empty, `steamos`, `22` | the Frame's address ("Set up the Frame…") |
| `FrameName` | empty | the Frame's name as "Find" saw it, looked for at every connection; empty for a typed address |
| `IdentityFile` | empty | the SSH key, set by "Set up the Frame…"; empty: OpenSSH's own keys and `~/.ssh/config` |
| `SshPath` | `C:\Windows\System32\OpenSSH\ssh.exe` | which ssh to run |
| `AgentCommand` | `~/.local/bin/framebridge-agent` | the command on the Frame |
| `Clipboard` | `Both` | `Off` / `ToFrame` / `ToPc` / `Both` |
| `CaptureHotkey` | `Ctrl+Alt+F12` | keyboard capture on and off |
| `CaptureMouse` | `true` | capture the mouse with the keyboard |
| `MouseSensitivity` | `1.0` | multiplier for mouse motion on the Frame |
| `MouseInVr`, `MouseVrHotkey` | `true`, `Ctrl+Alt+F11` | the laser instead of the pointer, and its hotkey (empty for none) |
| `LanguageHotkey` | `alt+shift` | `alt+shift` / `ctrl+shift` / `win+space` / `ctrl+space` / `none` |
| `SyncLayout` | `true` | type on the Frame in the Windows layout |
| `AutoCapture` | `ExceptStream` | `ExceptStream` / `Always` / `Off` |
| `HeadsetCapture` | `Off` | capture when the headset goes on: `Off` / `ControllersOff` / `Always` |
| `Screenshot` | `Clipboard` | Print Screen while capturing: `Clipboard` / `File` / `Both` / `Off` (goes to the Frame) |
| `ScreenshotCamera` | `true` | the room from the cameras is in the picture |
| `ScreenshotFolder` | empty | where the pictures go; empty: `Pictures\FrameBridge` |
| `KeepMediaKeysOnPc` | `true` | volume and media keys stay on the PC |
| `CaptureIndicator` | `Overlay` | `Overlay` (banner), `Notification`, `Off` (tray icon only) |
| `IndicatorPosition` | `TopCenter` | `TopCenter`, `BottomCenter`, `TopRight`, `BottomRight` |
| `VrBanner` | `true` | the banner in the headset too |
| `SoundFollowsHeadset` | `false` | sound back on the PC while the headset is off |
| `AutoSleep`, `AutoSleepMinutes` | `true`, `15` | putting the Frame to sleep when the headset is off and on battery, and after how long |
| `BatteryNotify`, `BatteryLowPercent` | `true`, `20` | notifications about the Frame's battery, and the first warning's percentage |
| `AwakeReminder`, `AwakeReminderMinutes` | `true`, `10` | the reminder that the headset is off but awake, and after how long |
| `UiLanguage` | empty | interface language: `en`, `ru` or another from `languages`; empty: as Windows |

**Interface language.** FrameBridge comes in English and Russian and follows Windows unless "Interface language" says otherwise. The strings are in `pc/Core/Languages/<tag>.json`, flat JSON of key → text. To add a language without rebuilding, put such a file (for example `de.json`) into `%APPDATA%\FrameBridge\languages` and restart FrameBridge; missing keys show in English, and a file named after a built-in language adds to and overrides its strings.

## FrameBridge on Linux

The packages are for Fedora (`.rpm`) and for Ubuntu and Debian (`.deb`), no older than Ubuntu 24.04. Capture has been tried on Fedora with KDE. In the folder with the package:

```bash
sudo dnf install ./FrameBridge-<version>-x86_64.rpm    # Fedora
sudo apt install ./FrameBridge-<version>-amd64.deb     # Ubuntu, Debian
```

Then start FrameBridge from the application menu; the rest is as in [Installation](#installation), from step 3. "Start at sign-in" in the settings adds it to the desktop's autostart, and signing out ends it. What differs from Windows:

- **Hotkeys.** `Ctrl+Super+F` captures and `Ctrl+Super+M` is "Mouse in VR": Ctrl+Alt with a function key switches the text console here.
- **Capture** goes through a system service, `framebridge-input`, which alone may read keyboards and mice. It starts when FrameBridge does, and serves only the user at the computer.
- **The tray icon** shows wherever the desktop has a tray; GNOME needs the AppIndicator extension. The windows need GTK 3; without it `framebridge --setup` asks its questions in the terminal.
- **The banner on the screen** shows in X11 sessions, and on Wayland where the desktop has layers for it (KDE does, GNOME doesn't) and gtk-layer-shell is installed; elsewhere a notification takes its place.
- **The clipboard** works in X11 sessions and on Wayland desktops that let programs watch it: KDE does, GNOME doesn't.
- **Languages** follow KDE's layouts and its keys for switching them; on other desktops the Frame keeps its own layout.
- **Files.** The settings are in `~/.config/FrameBridge/settings.json`, the log in `~/.local/share/FrameBridge/framebridge.log`.

## If something doesn't work

- **"Find" finds nothing.** Developer Mode must be on, and the Frame awake and on the same network as the PC (guest networks and "client isolation" keep them apart). Type the IP address by hand.
- **The Frame got a new address.** A Frame found with "Find" is found again by itself. For a typed address, open "Set up the Frame…" and press "Find".
- **The Frame refuses the key.** Press "Set up" again and approve the pairing in the headset, or set a password in the Developer section and type it in the ssh window.
- **Keys or the mouse do nothing after a reconnect.** The driver isn't loaded: restart SteamVR on the Frame. "Set up the Frame…" shows under "Connection" whether SteamVR has loaded it.
- **The log** is `%LOCALAPPDATA%\FrameBridge\framebridge.log` ("Open log…"). It holds neither typed keys nor clipboard contents.
- **What the Frame sees:** `ssh steamos@<frame-ip> '~/.local/bin/framebridge-agent --watch-vr-keyboard 60'` prints for a minute when keyboards open and close, what the headset is doing and who holds the dashboard pointer.

## Uninstalling

- **PC:** remove FrameBridge in Windows' installed apps. It first offers to remove FrameBridge from the Frame too: the agent, its battery service, the SteamVR driver and this PC's key (`%USERPROFILE%\.ssh\framebridge_rsa`, also from the Frame's `~/.ssh/authorized_keys`). For that the Frame must be on and in Developer Mode. Then it asks whether to delete the settings and the log.
- **Linux:** `sudo dnf remove framebridge` or `sudo apt remove framebridge` takes away the program and its service. The settings, the log and the key stay in your home folder, and FrameBridge stays on the Frame; the next point says how to remove it there.
- **Frame alone:** open the AppImage on the Frame and choose "Remove", or run it with `--uninstall`. From the source tree: `ssh steamos@<frame-ip> rm ~/.local/bin/framebridge-agent` and `.\driver\deploy.ps1 -Frame steamos@<frame-ip> -Unregister`.

## For developers

### What's inside

```
  protocol/     the protocol in dependency-free C11: can be embedded in any keyboard
  agent/        framebridge-agent for the Frame: keys and pointer, X11 and Desktop clipboard, X layout (setxkbmap),
                keyboards and headset through OpenVR, battery and its warnings, session over stdio
  driver/       SteamVR driver for the Frame: the virtual keyboard and mouse, and the mouse laser
  pc/Core/      the PC side without the system: ssh link, capture rules, settings, setup, languages
  pc/FrameBridge/  the rest for Windows: hooks, clipboard, layouts, tray and windows
  pc/FrameBridge.Linux/  the rest for Linux, still in the works: capture, KDE's layouts, the clipboard, the tray and the windows
  pc/linux-input/  framebridge-input, the system service that captures input on Linux
  pc/linux-clipboard/  framebridge-clipboard, the clipboard of a Linux desktop, with the agent's code
  pc/Tests/     checks of the core's rules
  packaging/    the Frame's AppImage and the PC's installer (build.ps1 in frame/ and windows/), icons,
                the .rpm and .deb (package.sh in linux/)
  tools/        agent_probe.py: checks the agent from the PC, types nothing; trim_font.py: makes the banners' font smaller
  docs/         protocol.md (wire format), commit_messages.md (commit rules)
  third_party/  OpenVR headers (BSD), the Roboto font (Apache 2.0) and the AppImage runtime's license (MIT)
```

```
FrameBridge.exe (tray) ──ssh -T steamos@frame ~/.local/bin/framebridge-agent──► framebridge-agent
     keys (evdev), mouse,           ⇄  clipboard, status,        ├─ driver socket → keyboard, mouse, laser
     clipboard, settings                Frame keyboard open,      ├─ CLIPBOARD on X :0 and :1, the Desktop's over Wayland
                                        headset on/off            ├─ setxkbmap on X :0 and :1
                                                                  └─ OpenVR: keyboard events,
                                                                     org.framekeyboard.panel, headset
```

- **The driver owns the input devices.** SteamVR's compositor reads keyboards and mice only when it starts, so devices made later would type nowhere. The driver makes "FrameBridge Keyboard" and "FrameBridge Mouse" when SteamVR loads it and keeps them across agent reconnects. The agent sends keys, pointer motion and laser commands over the driver's socket `$XDG_RUNTIME_DIR/framebridge-laser.sock`; without the driver it makes its own uinput devices.
- **The laser** is a SteamVR controller with the treadmill role, so the real controllers keep both hands. Its own input profile binds trigger, b and x to clicks, the joystick to scrolling, system to the dashboard, and `a` only to taking the dashboard pointer. When the dashboard closes in the middle of a drag, SteamVR loses its pointer and ignores that request; the driver then connects an invisible helper controller for two seconds, which frees the pointer.
- **Interfaces.** Keys go through `KeySink` (`agent/src/key_sink.hpp`), the mouse through `MouseSink` (`agent/src/mouse_sink.hpp`; the protocol carries relative motion, so the receiver decides what it moves) and the clipboard through `Clipboard` (`agent/src/clipboard.hpp`; X11 for Gamescope's displays, ext-data-control for the Desktop). Another keyboard can speak the protocol directly with `protocol/framebridge_protocol.{h,c}`.
- **The PC side is split.** `pc/Core` knows no operating system: it reaches hooks, clipboard and layouts through `IPlatform`, and the tray and windows through `IShell` (`pc/Core/Platform.cs`). `Bridge` starts and ends capture, `KeyRouter` decides which side gets each key.
- **Input on Linux.** The desktops' own way to capture input starts only at a screen edge, not at the press of a key, and a program that may read input devices sees every password typed. So `framebridge-input` alone may read them, as a user of its own. FrameBridge learns from it when its hotkeys are pressed, and everything else only while capturing, when the desktop gets none of it. The service works for the user at the computer with the screen unlocked, and gives keyboard and mouse back when FrameBridge ends or falls silent. `pc/linux-input/input_protocol.h` has the messages.
- **OpenVR** is loaded at run time from SteamVR (`VrKeyboard`, `agent/src/vr_keyboard.{hpp,cpp}`), so the agent runs without SteamVR and never starts it.
- **Setup** (`pc/Core/FrameSetup.cs`, `FrameDiscovery.cs`) finds Frames through Valve's devkit service (`_steamos-devkit._tcp` over mDNS) and pairs through its `/register` on port 32000.

### Building

[GitHub Actions](https://github.com/SoapyMan/FrameBridge/actions/workflows/build.yml) builds the packages for every change on `main`: the AppImage on an ARM machine, then with it inside the Windows installer and the `.rpm` and `.deb` for Linux, which it also installs and removes. A run's page has them under "Artifacts", with their SHA-256 in the summary. The checks of `pc/Core` run there on Linux and Windows.

By hand, the Frame can build its own binaries: the scripts copy the sources to a temporary folder there, build at idle priority with one job (so VR keeps running smoothly) and remove the folder. They need PowerShell on the PC and key login to the Frame.

```powershell
.\packaging\frame\build.ps1 -Frame steamos@<frame-ip>   # dist\FrameBridge-<version>-aarch64.AppImage
.\packaging\windows\build.ps1                          # dist\FrameBridge-<version>-setup.exe (.NET 8 SDK, Inno Setup 6)
```

For development, straight onto the Frame:

```powershell
.\agent\deploy.ps1 -Frame steamos@<frame-ip> -SelfTest
.\driver\deploy.ps1 -Frame steamos@<frame-ip> -Register
dotnet run --project .\pc\Tests
dotnet build .\pc\FrameBridge -c Release
```

`-SelfTest` makes the agent create a virtual keyboard, grab it exclusively and check that a key press arrives; nothing is typed into applications. `-Unregister` takes the driver away again. A FrameBridge from `dotnet build` needs the .NET 8 Desktop Runtime.

The Linux packages come from `packaging/linux/package.sh <the Frame's AppImage>`, run on Linux; `package-test.sh` beside it installs a package, looks whether everything in it runs and removes it, which is best done in a container. Both packages carry .NET and need the C library of the system they were built on or a newer one, so GitHub builds them on Ubuntu 24.04.

Without a package, from the sources, on a computer where the package isn't installed. It needs the .NET SDK, a compiler, cmake and headers: those of libinput and systemd for the service, whose script offers to install them, and those of xcb and Wayland for the clipboard (on Fedora `libxcb-devel wayland-devel`, on Ubuntu `libxcb1-dev libxcb-xfixes0-dev libxcb-res0-dev libwayland-dev`):

```bash
./pc/linux-input/install.sh                        # the capture service, asks for the sudo password; --remove takes it away
dotnet build pc/FrameBridge.Linux -c Release -o ~/framebridge
cmake -S pc/linux-clipboard -B build/clipboard && cmake --build build/clipboard
cmake --install build/clipboard --prefix ~/framebridge  # the clipboard, next to FrameBridge
./packaging/linux/install-desktop.sh ~/framebridge     # the application menu and the windows' icon; --remove takes them away
~/framebridge/FrameBridge --setup                  # once: find the Frame and connect to it
~/framebridge/FrameBridge                          # Ctrl+Super+F captures, Ctrl+Super+M is "Mouse in VR"
```

### Checking without typing

```powershell
python .\tools\agent_probe.py steamos@<frame-ip>
```

It starts two agents with `--keys none` (keys go nowhere), sends key presses and checks the clipboard round trip. This **overwrites the Frame's clipboard once**.

The wire format is in [docs/protocol.md](docs/protocol.md).

## Credits and license

- [Frametop](https://github.com/Frametop/frametop) showed the treadmill-role laser, and [Frame Control](https://github.com/saphid/frame-control) the devkit service's discovery and pairing; FrameBridge's code for both is its own.
- The OpenVR headers are Valve's (BSD), the AppImage runtime is AppImage's type2-runtime (MIT), the banners in VR are drawn with Google's Roboto (Apache 2.0) and StbTrueTypeSharp (public domain); see [third_party](third_party/README.md).

FrameBridge is under the [MIT license](LICENSE).
