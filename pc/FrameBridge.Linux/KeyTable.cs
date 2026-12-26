namespace FrameBridge;

// Linux's evdev codes and the core's key numbers (Windows' virtual keys) for
// the same physical keys, and the names settings.json gives them.
static class KeyTable
{
    static readonly (ushort Evdev, int Vk, string Name)[] Keys = Build().ToArray();
    static readonly Dictionary<int, int> VkOf = Keys.ToDictionary(key => (int)key.Evdev, key => key.Vk);

    static IEnumerable<(ushort, int, string)> Build()
    {
        static IEnumerable<(ushort, int, string)> Row(int first, string letters) =>
            letters.Select((letter, i) => ((ushort)(first + i), (int)letter, letter.ToString()));
        foreach (var key in Row(16, "QWERTYUIOP").Concat(Row(30, "ASDFGHJKL")).Concat(Row(44, "ZXCVBNM")))
        {
            yield return key;
        }
        for (var i = 0; i < 10; ++i)
        {
            yield return ((ushort)(2 + i), '0' + (i + 1) % 10, "D" + (i + 1) % 10);
        }
        for (var i = 1; i <= 24; ++i)
        {
            yield return ((ushort)(i <= 10 ? 58 + i : i <= 12 ? 76 + i : 170 + i), 0x6F + i, "F" + i);
        }
        ushort[] pad = { 82, 79, 80, 81, 75, 76, 77, 71, 72, 73 };
        for (var i = 0; i < pad.Length; ++i)
        {
            yield return (pad[i], 0x60 + i, "NumPad" + i);
        }
        foreach (var key in new (ushort, int, string)[]
        {
            (1, 0x1B, "Escape"), (12, 0xBD, "OemMinus"), (13, 0xBB, "Oemplus"), (14, 0x08, "Back"), (15, 0x09, "Tab"),
            (26, 0xDB, "OemOpenBrackets"), (27, 0xDD, "Oem6"), (28, 0x0D, "Return"), (39, 0xBA, "Oem1"),
            (40, 0xDE, "Oem7"), (41, 0xC0, "Oemtilde"), (43, 0xDC, "Oem5"), (51, 0xBC, "Oemcomma"),
            (52, 0xBE, "OemPeriod"), (53, 0xBF, "OemQuestion"), (57, 0x20, "Space"), (58, 0x14, "Capital"),
            (86, 0xE2, "OemBackslash"), (55, 0x6A, "Multiply"), (74, 0x6D, "Subtract"), (78, 0x6B, "Add"),
            (83, 0x6E, "Decimal"), (98, 0x6F, "Divide"), (69, 0x90, "NumLock"), (70, 0x91, "Scroll"),
            (99, 0x2C, "PrintScreen"), (119, 0x13, "Pause"), (102, 0x24, "Home"), (103, 0x26, "Up"),
            (104, 0x21, "PageUp"), (105, 0x25, "Left"), (106, 0x27, "Right"), (107, 0x23, "End"), (108, 0x28, "Down"),
            (109, 0x22, "PageDown"), (110, 0x2D, "Insert"), (111, 0x2E, "Delete"), (127, 0x5D, "Apps"),
            (42, 0xA0, "LShiftKey"), (54, 0xA1, "RShiftKey"), (29, 0xA2, "LControlKey"), (97, 0xA3, "RControlKey"),
            (56, 0xA4, "LMenu"), (100, 0xA5, "RMenu"), (125, 0x5B, "LWin"), (126, 0x5C, "RWin"),
            (113, 0xAD, "VolumeMute"), (114, 0xAE, "VolumeDown"), (115, 0xAF, "VolumeUp"),
            (163, 0xB0, "MediaNextTrack"), (165, 0xB1, "MediaPreviousTrack"), (166, 0xB2, "MediaStop"),
            (164, 0xB3, "MediaPlayPause"),
        })
        {
            yield return key;
        }
    }

    // As System.Windows.Forms.Keys knows them, which settings.json is written in.
    static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = "Return", ["CapsLock"] = "Capital", ["Prior"] = "PageUp", ["Next"] = "PageDown", ["Snapshot"] = "PrintScreen",
        ["OemSemicolon"] = "Oem1", ["OemQuotes"] = "Oem7", ["OemCloseBrackets"] = "Oem6", ["OemPipe"] = "Oem5",
        ["Oem2"] = "OemQuestion", ["Oem3"] = "Oemtilde", ["Oem4"] = "OemOpenBrackets", ["Oem102"] = "OemBackslash",
    };

    public static int ByName(string name)
    {
        name = Aliases.GetValueOrDefault(name, name);
        var key = Array.Find(Keys, key => string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase));
        return key.Vk != 0 ? key.Vk : throw new ArgumentException("no such key: " + name);
    }

    // As settings.json writes it; null for a key it has no name for.
    public static string? NameOf(int evdev) => Array.Find(Keys, key => key.Evdev == evdev).Name;

    // The number the core knows the key by; one of its own for the rest.
    public static int Vk(int evdev) => VkOf.GetValueOrDefault(evdev, 0x10000 + evdev);

    public static ushort Evdev(int vk) => Array.Find(Keys, key => key.Vk == vk).Evdev;

    // What the Frame gets for the key, 0 when it stays here: the same keys as
    // from Windows (pc/FrameBridge/ScanCodes.cs).
    public static ushort ForFrame(int evdev, bool includeMedia) => evdev switch
    {
        113 or 114 or 115 or 163 or 164 or 165 or 166 => includeMedia ? (ushort)evdev : (ushort)0,
        >= 1 and <= 83 or >= 86 and <= 89 or >= 92 and <= 94 or >= 96 and <= 100 or >= 102 and <= 111 or 117 or 119
            or >= 121 and <= 127 or >= 183 and <= 194 => (ushort)evdev,
        _ => 0,
    };
}
