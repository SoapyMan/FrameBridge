using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FrameBridge;

// A low-level keyboard hook that, while capture is on, takes every physical
// key away from Windows and hands it to the Frame as an evdev code.
//
// Ownership is decided per key at its press: a key pressed while capturing
// belongs to the Frame until it is released, a key pressed before belongs to
// Windows, so neither side ever sees a release without its press (Ctrl held
// for the capture hotkey still comes up in Windows). Injected input, such as
// keys a streaming host types on this PC for the Frame, is never captured, so
// nothing can loop back. The callback only queues; it never blocks. The hook
// has a thread of its own, so keys don't wait for a busy UI thread; `gate_`
// guards everything the two share.
sealed class KeyboardCapture : IDisposable
{
    const int WH_KEYBOARD_LL = 13;
    const int LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10, LLKHF_UP = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT
    {
        public int vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public IntPtr hwnd;
        public int message;
        public IntPtr wParam, lParam;
        public int time, x, y, lPrivate;
    }

    [DllImport("user32.dll")]
    static extern int GetMessage(out MSG message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint thread, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
    const int WM_QUIT = 0x12;

    // Bridge: FrameBridge took the key itself, neither side sees it.
    enum Owner { Pc, Frame, Bridge }

    readonly Thread thread_;
    readonly ManualResetEventSlim ready_ = new();
    readonly object gate_ = new();
    HookProc? proc_; // kept alive for as long as the hook exists
    IntPtr hook_;
    uint threadId_;
    Exception? failure_;
    readonly Dictionary<int, (Owner Owner, ushort Code)> held_ = new();
    readonly HashSet<int> modifiers_ = new(); // physical modifier VKs held
    readonly SynchronizationContext ui_;
    Hotkey hotkey_;
    bool hotkeyHeld_;
    Hotkey? mouseVrHotkey_;
    bool mouseVrHeld_;
    // The language switch while capturing (Windows doesn't see it then):
    // a pair (Alt+Shift, Ctrl+Shift) switches when one of it comes up with
    // no other key pressed meanwhile; Win/Ctrl+Space switches on Space,
    // which then reaches neither side.
    string languageHotkey_ = "alt+shift";
    bool pairArmed_;
    int swallowedSpace_; // the Space id whose release is swallowed too
    volatile bool capturing_;

    public bool Capturing => capturing_;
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

    public KeyboardCapture(Hotkey hotkey)
    {
        hotkey_ = hotkey;
        ui_ = SynchronizationContext.Current ?? throw new InvalidOperationException("needs the UI thread");
        thread_ = new Thread(Run) { IsBackground = true, Name = "keyboard hook", Priority = ThreadPriority.Highest };
        thread_.Start();
        ready_.Wait();
        if (failure_ != null)
        {
            throw failure_;
        }
    }

    void Run()
    {
        threadId_ = GetCurrentThreadId();
        proc_ = Callback;
        hook_ = SetWindowsHookEx(WH_KEYBOARD_LL, proc_, GetModuleHandle(null), 0);
        if (hook_ == IntPtr.Zero)
        {
            failure_ = new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx (keyboard)");
            ready_.Set();
            return;
        }
        ready_.Set();
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
        {
            // Low-level hooks are called from this loop; it has nothing else to do.
        }
        UnhookWindowsHookEx(hook_);
    }

    public void SetHotkey(Hotkey hotkey)
    {
        lock (gate_)
        {
            hotkey_ = hotkey;
        }
    }

    // The settings window records a new hotkey: the current ones pass
    // through as ordinary keys meanwhile.
    public bool HotkeysPaused { get; set; }
    // Null: no such hotkey.
    public void SetMouseVrHotkey(Hotkey? hotkey)
    {
        lock (gate_)
        {
            mouseVrHotkey_ = hotkey;
        }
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
                return true; // Windows' auto-repeat of the swallowed Space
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

    IntPtr Callback(int code, IntPtr message, IntPtr data)
    {
        if (code < 0)
        {
            return CallNextHookEx(hook_, code, message, data);
        }
        bool taken;
        lock (gate_)
        {
            taken = Take(data);
        }
        return taken ? 1 : CallNextHookEx(hook_, code, message, data);
    }

    // Whether the key is kept from Windows.
    bool Take(IntPtr data)
    {
        var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
        if ((key.flags & LLKHF_INJECTED) != 0)
        {
            return false;
        }
        var up = (key.flags & LLKHF_UP) != 0;
        var extended = (key.flags & LLKHF_EXTENDED) != 0;
        if (Hotkey.IsModifier(key.vkCode))
        {
            if (up)
            {
                modifiers_.Remove(key.vkCode);
            }
            else
            {
                modifiers_.Add(key.vkCode);
            }
        }

        // The hotkeys toggle capture and Mouse in VR.
        if (!HotkeysPaused && key.vkCode == hotkey_.Vk && TakeHotkey(hotkey_, ref hotkeyHeld_, up, HotkeyPressed))
        {
            return true;
        }
        if (!HotkeysPaused && mouseVrHotkey_ is { } mouseVr && key.vkCode == mouseVr.Vk &&
            TakeHotkey(mouseVr, ref mouseVrHeld_, up, MouseVrHotkeyPressed))
        {
            return true;
        }

        // The keyboard driver's own fake Shift around navigation keys, and the
        // Ctrl Windows adds to AltGr, are not keys.
        var scan = key.scanCode & 0xFF;
        if ((key.scanCode & 0x200) != 0 || (extended && scan is 0x2A or 0x36))
        {
            return Capturing;
        }

        var id = scan | (extended ? 0x100 : 0) | (key.vkCode << 16);
        if (!(up ? false : held_.ContainsKey(id)) && LanguageKey(key.vkCode, id, up))
        {
            return true;
        }
        if (!up)
        {
            if (held_.TryGetValue(id, out var holder))
            {
                // Windows' own auto-repeat: the Frame repeats by itself.
                return holder.Owner != Owner.Pc;
            }
            if (Capturing && TakesScreenshots && key.vkCode == 0x2C && !Ctrl && !Alt && !Win)
            {
                held_[id] = (Owner.Bridge, 0);
                var shift = Shift;
                ui_.Post(_ => ScreenshotPressed?.Invoke(shift), null);
                return true;
            }
            var evdev = ScanCodes.ToEvdev(scan, extended, key.vkCode, IncludeMedia);
            if (Capturing && evdev != 0)
            {
                held_[id] = (Owner.Frame, evdev);
                Key?.Invoke(evdev, true);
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

    public void Dispose()
    {
        SetCapturing(false);
        PostThreadMessage(threadId_, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread_.Join(1000);
    }
}

// "Ctrl+Alt+F12": modifiers (Ctrl, Alt, Shift, Win) and one key named as in
// System.Windows.Forms.Keys.
readonly record struct Hotkey(bool Ctrl, bool Alt, bool Shift, bool Win, int Vk)
{
    const int LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5,
              LWin = 0x5B, RWin = 0x5C;

    public static bool IsModifier(int vk) => vk is >= LShift and <= RAlt or LWin or RWin;

    public bool Matches(HashSet<int> held) =>
        Ctrl == (held.Contains(LCtrl) || held.Contains(RCtrl)) &&
        Alt == (held.Contains(LAlt) || held.Contains(RAlt)) &&
        Shift == (held.Contains(LShift) || held.Contains(RShift)) &&
        Win == (held.Contains(LWin) || held.Contains(RWin));

    public static Hotkey Parse(string text)
    {
        bool ctrl = false, alt = false, shift = false, win = false;
        int vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
            case "ctrl" or "control":
                ctrl = true;
                break;
            case "alt":
                alt = true;
                break;
            case "shift":
                shift = true;
                break;
            case "win" or "super":
                win = true;
                break;
            default:
                vk = (int)Enum.Parse<Keys>(raw, true);
                break;
            }
        }
        if (vk == 0)
        {
            throw new FormatException("the hotkey needs a key besides modifiers: " + text);
        }
        return new Hotkey(ctrl, alt, shift, win, vk);
    }
}
