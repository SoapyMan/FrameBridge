# FrameBridge development

The PC's keyboard, mouse and clipboard for a Steam Frame: a Windows tray
helper (`pc/`: `Core` for every system, `FrameBridge` for Windows,
`FrameBridge.Linux` for Linux with the capture service `linux-input` and the
clipboard helper `linux-clipboard`), an agent on the Frame (`agent/`), a SteamVR driver that owns
the virtual keyboard and mouse and the mouse laser (`driver/`, it builds the
agent's uinput code in) and the protocol between them
(`protocol/`, `docs/protocol.md`). Read `README.md` before changing behavior.
The README is in English (`README.md`) and Russian (`README.ru.md`): change both in the same
commit, with the same structure, links and language switcher, and name interface items as
`pc/Core/Languages/<tag>.json` names them in that language.

- **Builds on the Frame** (`agent/deploy.ps1`, `driver/deploy.ps1`, `packaging/frame/build.ps1`) run at idle priority with one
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
- `pc/Core` stays free of any operating system and window toolkit: what needs one goes behind
  `IPlatform` or `IShell`. Run `dotnet run --project pc/Tests` after changing it.
- `pc/linux-input` alone reads input devices on Linux: it never logs what it reads, tells the program
  nothing but its hotkeys outside capture, and returns only media keys to the desktop. After changing
  it run `python3 tests/service_test.py <framebridge-input>` where the user may open `/dev/uinput`.
- Test keyboards never press Alt with a function key: Ctrl+Alt+F1…F12 switches the text console,
  and a headset loses its keyboard. Nothing makes virtual devices on a Frame while it is worn.
- Keys are Linux evdev codes on the wire, never Windows scan codes or
  virtual keys.
- The agent changes nothing persistent on the Frame: no services, no Steam or
  SteamVR files. The X layout it sets goes back when the session ends.
- The driver is registered only by `driver/deploy.ps1 -Register` or the AppImage's install
  (the user's `openvrpaths.vrpath`, through `vrpathreg`) and never patches SteamVR. Its
  controller is a treadmill (set in Activate, never a hand), so the real
  controllers keep both hands; it takes the dashboard pointer only through
  its `a` button, bound to switchlaserhand alone. The helper hand is the one
  exception: no buttons are ever pressed on it, and it is connected for two
  seconds only while no controller is on and SteamVR has lost the pointer.
- Full Keyboard for Steam Frame is watched only through public OpenVR (its
  overlay `org.framekeyboard.panel`); FrameBridge doesn't depend on it.
- Packages: `packaging/frame` makes the AppImage (AppRun installs into the user's home only),
  `packaging/windows` the per-user Inno Setup installer; both go to `dist/`, which stays out of
  Git. `.github/workflows/build.yml` builds both on GitHub with the same scripts, without the Frame.
  A pushed tag `v*` puts the packages into a draft release, with the annotated tag's message as notes
  (`git tag -a v0.8.1 --cleanup=whitespace -F notes.md`, or Git drops the headings); the user publishes it.
  "Set up the Frame…" lets ssh itself ask for the Frame's password in its own console
  window: the helper never reads, logs or stores it.
- Vendored code keeps its pinned revision and license (`third_party/`).
- C++: `.clang-format` if present, comments for non-obvious ownership and
  cleanup order.

## Commits

- Commit only when the user asks. Write commit messages following `docs/commit_messages.md`.
- Before running `git commit`, prepare the commit following "Review before committing" in
  `docs/commit_messages.md` (check the index, stage only the task files or use
  `git commit --only` when others have staged files), show the user the file list and the full
  commit message, and commit only after the user confirms.
- Git stays local until the user asks to push.
