namespace FrameBridge;

// One physical key's press or release. `Vk` is Windows' number for the key on
// every platform, `Id` tells keys apart that share it, `Evdev` is what the
// Frame gets, 0 for a key that stays on the PC. `Fake`: not a key at all, but
// something the PC's keyboard driver adds around one.
readonly record struct KeyStroke(int Vk, int Id, ushort Evdev, bool Up, bool Fake = false);

// Decides who gets each key while capture is on or off: the PC, the Frame, or
// FrameBridge itself for its hotkeys, the language switch and Print Screen.
//
// Ownership is decided per key at its press: a key pressed while capturing
// belongs to the Frame until it is released, a key pressed before belongs to
// the PC, so neither side ever sees a release without its press (Ctrl held
// for the capture hotkey still comes up on the PC). The platform's hook calls
// Take() on a thread of its own; `gate_` guards what it shares with the UI.
sealed class KeyRouter
{
    // Bridge: FrameBridge took the key itself, neither side sees it.
    enum Owner { Pc, Frame, Bridge }

    readonly object gate_ = new();
    readonly SynchronizationContext ui_;
    readonly Dictionary<int, (Owner Owner, ushort Code)> held_ = new();
    readonly HashSet<int> modifiers_ = new(); // physical modifier VKs held
    Hotkey hotkey_;
    bool hotkeyHeld_;
    Hotkey? mouseVrHotkey_;
    bool mouseVrHeld_;
    // The language switch while capturing (the PC doesn't see it then):
    // a pair (Alt+Shift, Ctrl+Shift) switches when one of it comes up with
    // no other key pressed meanwhile; Win/Ctrl+Space switches on Space,
    // which then reaches neither side.
    string languageHotkey_ = "alt+shift";
    bool pairArmed_;
    int swallowedSpace_; // the Space id whose release is swallowed too
    volatile bool capturing_;

    public bool Capturing => capturing_;
    // Volume and media keys go to the Frame too: the platform gives them an
    // Evdev code only then.
    public bool IncludeMedia { get; set; }
    // Raised on the hook thread: queue it and return.
    public event Action<ushort, bool>? Key;
    // Raised on the UI thread when the hotkey is pressed.
    public event Action? HotkeyPressed;
    // Raised on the UI thread when the Mouse in VR hotkey is pressed.
    public event Action? MouseVrHotkeyPressed;
    // Raised on the UI thread when the language hotkey switches language.
    public event Action? LanguageSwitched;

    // Print Screen while capturing takes a picture instead of going to the
    // Frame. Raised on the UI thread; true with Shift.
    public bool TakesScreenshots { get; set; }
    public event Action<bool>? ScreenshotPressed;

    // "alt+shift", "ctrl+shift", "win+space", "ctrl+space" or "none".
    public void SetLanguageHotkey(string value)
    {
        lock (gate_)
        {
            languageHotkey_ = value;
        }
    }

    public KeyRouter(SynchronizationContext ui) => ui_ = ui;

    public void SetHotkey(Hotkey hotkey)
    {
        lock (gate_)
        {
            hotkey_ = hotkey;
        }
        Changed?.Invoke();
    }

    // The settings window records a new hotkey: the current ones pass
    // through as ordinary keys meanwhile.
    volatile bool hotkeysPaused_;
    public bool HotkeysPaused
    {
        get => hotkeysPaused_;
        set
        {
            hotkeysPaused_ = value;
            Changed?.Invoke();
        }
    }

    // Capturing or the hotkeys changed: for a platform that shows us only
    // the keys we asked for. Raised on the thread that changed them.
    public event Action? Changed;
    public IReadOnlyList<Hotkey> Hotkeys
    {
        get
        {
            lock (gate_)
            {
                return hotkeysPaused_ ? Array.Empty<Hotkey>()
                       : mouseVrHotkey_ is { } mouseVr ? new[] { hotkey_, mouseVr }
                                                       : new[] { hotkey_ };
            }
        }
    }

    // The platform can't capture any more, or never could: `reason` is a key
    // of the interface's words. Any thread; the event comes on the UI's.
    public event Action<string>? CaptureLost;
    public void LoseCapture(string reason) => ui_.Post(_ => CaptureLost?.Invoke(reason), null);

    // Null: no such hotkey.
    public void SetMouseVrHotkey(Hotkey? hotkey)
    {
        lock (gate_)
        {
            mouseVrHotkey_ = hotkey;
        }
        Changed?.Invoke();
    }

    // A hotkey works with capture on or off and never reaches either side:
    // its press raises `pressed` once, its release is swallowed too.
    bool TakeHotkey(Hotkey hotkey, ref bool held, bool up, Action? pressed)
    {
        if (!up && (held || hotkey.Matches(modifiers_)))
        {
            if (!held)
            {
                held = true;
                ui_.Post(_ => pressed?.Invoke(), null);
            }
            return true;
        }
        if (up && held)
        {
            held = false;
            return true;
        }
        return false;
    }

    // Turning capture off leaves keys the Frame owns to finish there: their
    // releases still go to the Frame, which also gets a release-all first:
    // once this returns, no press is on its way from the hook any more.
    public void SetCapturing(bool on)
    {
        lock (gate_)
        {
            capturing_ = on;
            pairArmed_ = false;
        }
        Changed?.Invoke();
    }

    bool Held(params int[] vks) => vks.Any(modifiers_.Contains);
    bool Shift => Held(0xA0, 0xA1);
    bool Ctrl => Held(0xA2, 0xA3);
    bool Alt => Held(0xA4, 0xA5);
    bool Win => Held(0x5B, 0x5C);

    // Before the key goes on: true when it is a Space the switch swallows.
    bool LanguageKey(int vk, int id, bool up)
    {
        if (!Capturing || languageHotkey_ == "none")
        {
            pairArmed_ = false;
            return false;
        }
        if (vk == 0x20 && languageHotkey_ is "win+space" or "ctrl+space")
        {
            if (up)
            {
                if (swallowedSpace_ == id)
                {
                    swallowedSpace_ = 0;
                    return true;
                }
                return false;
            }
            if (swallowedSpace_ == id)
            {
                return true; // the PC's auto-repeat of the swallowed Space
            }
            var only = languageHotkey_ == "win+space" ? Win && !Ctrl && !Alt && !Shift
                                                     : Ctrl && !Win && !Alt && !Shift;
            if (only)
            {
                swallowedSpace_ = id;
                ui_.Post(_ => LanguageSwitched?.Invoke(), null);
                return true;
            }
            return false;
        }
        if (languageHotkey_ is "alt+shift" or "ctrl+shift")
        {
            var pair = languageHotkey_ == "alt+shift" ? Alt && Shift && !Ctrl && !Win
                                                      : Ctrl && Shift && !Alt && !Win;
            if (!Hotkey.IsModifier(vk))
            {
                pairArmed_ = false;
            }
            else if (!up)
            {
                pairArmed_ = pair;
            }
            else if (pairArmed_)
            {
                pairArmed_ = false;
                ui_.Post(_ => LanguageSwitched?.Invoke(), null);
            }
        }
        return false;
    }

    // Whether the key is kept from the PC.
    public bool Take(KeyStroke key)
    {
        lock (gate_)
        {
            return Route(key);
        }
    }

    bool Route(KeyStroke key)
    {
        var up = key.Up;
        if (Hotkey.IsModifier(key.Vk))
        {
            if (up)
            {
                modifiers_.Remove(key.Vk);
            }
            else
            {
                modifiers_.Add(key.Vk);
            }
        }

        // The hotkeys toggle capture and Mouse in VR.
        if (!HotkeysPaused && key.Vk == hotkey_.Vk && TakeHotkey(hotkey_, ref hotkeyHeld_, up, HotkeyPressed))
        {
            return true;
        }
        if (!HotkeysPaused && mouseVrHotkey_ is { } mouseVr && key.Vk == mouseVr.Vk &&
            TakeHotkey(mouseVr, ref mouseVrHeld_, up, MouseVrHotkeyPressed))
        {
            return true;
        }

        if (key.Fake)
        {
            return Capturing;
        }

        var id = key.Id;
        if (!(up ? false : held_.ContainsKey(id)) && LanguageKey(key.Vk, id, up))
        {
            return true;
        }
        if (!up)
        {
            if (held_.TryGetValue(id, out var holder))
            {
                // The PC's own auto-repeat: the Frame repeats by itself.
                return holder.Owner != Owner.Pc;
            }
            if (Capturing && TakesScreenshots && key.Vk == 0x2C && !Ctrl && !Alt && !Win)
            {
                held_[id] = (Owner.Bridge, 0);
                var shift = Shift;
                ui_.Post(_ => ScreenshotPressed?.Invoke(shift), null);
                return true;
            }
            if (Capturing && key.Evdev != 0)
            {
                held_[id] = (Owner.Frame, key.Evdev);
                Key?.Invoke(key.Evdev, true);
                return true;
            }
            held_[id] = (Owner.Pc, 0);
            return false;
        }
        if (held_.Remove(id, out var released) && released.Owner != Owner.Pc)
        {
            if (released.Owner == Owner.Frame)
            {
                Key?.Invoke(released.Code, false);
            }
            return true;
        }
        return false;
    }
}
