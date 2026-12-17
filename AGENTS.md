# FrameBridge development

The PC's keyboard, mouse and clipboard for a Steam Frame: a Windows tray
helper (`pc/`), an agent on the Frame (`agent/`) and the protocol between them
(`protocol/`, `docs/protocol.md`). Read `README.md` before changing behavior.
The README is in Russian; keep it current with every user-visible change.

- **Builds on the Frame** (`agent/deploy.ps1`) run at idle priority with one
  job (`nice -n 19 ionice -c3 ... -j1`): parallel builds starved
  vrcompositor and SteamOS killed it. Tell the user before starting one.
  The sources go to a temporary folder that is removed afterwards; keep no
  source checkout on the Frame.
- Never log typed keys, clipboard contents or field values; STATUS frames
  and logs carry fixed descriptions only.
- Every held key and button has a release path: release-all on capture off,
  link loss, silence, end of stream, headset off and exit.
- Tests that create input devices grab them exclusively and never type into
  the user's focused application.
- Keys are Linux evdev codes on the wire, never Windows scan codes or
  virtual keys.
- The agent changes nothing persistent on the Frame: no services, no Steam or
  SteamVR files. The X layout it sets goes back when the session ends.
- Full Keyboard for Steam Frame is watched only through public OpenVR (its
  overlay `org.framekeyboard.panel`); FrameBridge doesn't depend on it.
- Vendored code keeps its pinned revision and license (`third_party/`).
- C++: `.clang-format` if present, comments for non-obvious ownership and
  cleanup order. Git stays local until the user asks to push.
