namespace FrameBridge;

// What the core asks of the operating system and of the program's windows.
// Everything here is called on the UI thread, whose SynchronizationContext
// Bridge gets; events may come from any thread unless said otherwise.

interface IPlatform
{
    // Hands every physical key to `router` until disposed; the router says
    // which ones the PC doesn't get.
    IDisposable CaptureKeyboard(KeyRouter router);
    IMouseCapture CaptureMouse();
    IClipboard OpenClipboard();
    ILayouts Layouts { get; }
    // The code KeyRouter gets for the key with this name ("F12"), as in
    // System.Windows.Forms.Keys. Throws FormatException or ArgumentException.
    int KeyCode(string name);
    // Null where sound can't follow the headset.
    ISoundOutputs? Sound { get; }
    // Whether the screen is locked: nobody is at this PC then.
    bool Locked { get; }
}

interface IMouseCapture : IDisposable
{
    double Sensitivity { get; set; }
    bool Capturing { get; }
    // Raised on the capture's own thread: queue and return.
    event Action<short, short>? Moved;
    event Action<short, short>? Wheel;
    event Action<ushort, bool>? Button;
    void SetCapturing(bool on);
}

// Why a copy should stay on this PC.
enum ClipboardPrivacy
{
    None,
    OptOut,  // kept out of histories and clouds: sent only when asked for
    Private, // a password manager's: never sent
}

interface IClipboard : IDisposable
{
    // Whether copies are wanted at all; none are read otherwise.
    bool Watching { set; }
    // Another program put something there. Raised on the UI thread.
    event Action? Changed;
    ClipboardPrivacy Privacy { get; }
    string? Text { get; }
    // False when it couldn't be put there. Either may raise Changed later.
    bool SetText(string text);
    bool SetPicture(byte[] png);
}

// One of the PC's keyboard layouts: `Id` is the platform's own, `Xkb` what
// the Frame calls it, `ShortName` what the banner shows ("RU").
readonly record struct KeyboardLayout(long Id, string Xkb, string ShortName);

interface ILayouts
{
    IReadOnlyList<KeyboardLayout> Installed();
    // The one the user types in now; null when the platform can't tell.
    KeyboardLayout? Current();
    void Activate(KeyboardLayout layout);
}

// A picture for the headset: rows of RGBA, alpha not multiplied in.
sealed record RgbaImage(int Width, int Height, byte[] Pixels);

// What a banner is about, told by its stripe: orange while the keyboard goes
// to the Frame and for warnings, green when it has come back, blue otherwise.
enum BannerKind { Capture, Released, Message, Warning }

// The banner on the PC's screen.
interface IIndicator
{
    IndicatorPosition Position { get; set; }
    // Stays until Clear() or the next message.
    void ShowCapturing(string title, string detail);
    void ShowMessage(string title, string detail, int milliseconds, BannerKind kind);
    void Clear();
}

// The program's own surface: the tray icon, its menu and the windows.
interface IShell
{
    IIndicator Indicator { get; }
    // Something shown may have changed: the icon, the menu, open settings.
    void Update();
    void Notify(string title, string text, int milliseconds, bool warning);
    void OpenSetup();
    // Asks with the text of this key whether to open the setup. False when it
    // is open already, and nothing was asked.
    bool OfferSetup(string messageKey);
    void SetAutostart(bool on);
    // The interface's words are another language's from now on.
    void LanguageChanged();
}
