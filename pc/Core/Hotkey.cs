namespace FrameBridge;

// "Ctrl+Alt+F12": modifiers (Ctrl, Alt, Shift, Win) and one key. Keys are
// numbered as Windows' virtual keys, on every platform.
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

    // On Linux Ctrl+Alt+F1…F12 shows another text console: the desktop, and
    // with it capture, is gone until Ctrl+Alt with its own number.
    public bool SwitchesConsole => Ctrl && Alt && Vk is >= 0x70 and <= 0x7B;

    // `keyCode`: the platform's IPlatform.KeyCode.
    public static Hotkey Parse(string text, Func<string, int> keyCode)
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
                vk = keyCode(raw);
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
