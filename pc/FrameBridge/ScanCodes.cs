namespace FrameBridge;

// Physical key → Linux evdev code, from the PS/2 set-1 scan code Windows
// reports in a low-level hook plus its E0 ("extended") flag. Windows' active
// layout plays no part: the Frame decides what each key means.
static class ScanCodes
{
    const int VK_PAUSE = 0x13, VK_NUMLOCK = 0x90;

    // Codes 0x01..0x58 without E0 equal their evdev codes (KEY_ESC = 1 ...
    // KEY_F12 = 88), as in the Linux atkbd driver, except 0x54 (Alt+PrintScreen).
    static readonly Dictionary<int, ushort> Plain = new()
    {
        [0x54] = 99,  // SysRq
        [0x59] = 117, // KP equals (some keyboards)
        [0x64] = 183, [0x65] = 184, [0x66] = 185, [0x67] = 186, [0x68] = 187, // F13..F17
        [0x69] = 188, [0x6A] = 189, [0x6B] = 190, [0x6C] = 191, [0x6D] = 192, // F18..F22
        [0x6E] = 193, [0x76] = 194,                                         // F23, F24
        [0x70] = 93,  // Katakana/Hiragana
        [0x73] = 89,  // Ro
        [0x79] = 92,  // Henkan
        [0x7B] = 94,  // Muhenkan
        [0x7D] = 124, // Yen
        [0x7E] = 121, // KP comma (ABNT2)
        [0xF1] = 123, // Hanja
        [0xF2] = 122, // Hangeul
    };

    static readonly Dictionary<int, ushort> Extended = new()
    {
        [0x1C] = 96,  // KP Enter
        [0x1D] = 97,  // Right Ctrl
        [0x35] = 98,  // KP /
        [0x37] = 99,  // PrintScreen
        [0x38] = 100, // Right Alt (AltGr)
        [0x45] = 69,  // Num Lock
        [0x46] = 119, // Ctrl+Break
        [0x47] = 102, [0x48] = 103, [0x49] = 104, // Home, Up, PageUp
        [0x4B] = 105, [0x4D] = 106,               // Left, Right
        [0x4F] = 107, [0x50] = 108, [0x51] = 109, // End, Down, PageDown
        [0x52] = 110, [0x53] = 111,               // Insert, Delete
        [0x5B] = 125, [0x5C] = 126, [0x5D] = 127, // Left Win, Right Win, Menu
    };

    // Volume and media keys: forwarded only when the user wants them on the Frame.
    static readonly Dictionary<int, ushort> Media = new()
    {
        [0x10] = 165, [0x19] = 163, [0x20] = 113, [0x22] = 164, [0x24] = 166, // prev, next, mute, play, stop
        [0x2E] = 114, [0x30] = 115,                                           // volume down, up
    };

    // 0 for keys that are not forwarded (Windows keeps them).
    public static ushort ToEvdev(int scanCode, bool extended, int vk, bool includeMedia)
    {
        if (vk == VK_PAUSE)
        {
            return 119; // Pause arrives as 0x45 without E0, like Num Lock's code
        }
        if (vk == VK_NUMLOCK)
        {
            return 69;
        }
        if (extended)
        {
            if (Extended.TryGetValue(scanCode, out var code))
            {
                return code;
            }
            return includeMedia && Media.TryGetValue(scanCode, out code) ? code : (ushort)0;
        }
        if (scanCode is >= 0x01 and <= 0x58 && scanCode != 0x54)
        {
            return (ushort)scanCode;
        }
        return Plain.TryGetValue(scanCode, out var plain) ? plain : (ushort)0;
    }
}
