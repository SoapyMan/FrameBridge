using Microsoft.Win32;

namespace FrameBridge;

// The core's way to Windows: low-level hooks, the clipboard and the installed
// keyboard layouts.
sealed class WindowsPlatform : IPlatform
{
    public ILayouts Layouts { get; } = new Layouts();
    public ISoundOutputs? Sound { get; } = new SoundOutputs();
    public IDisposable CaptureKeyboard(KeyRouter router) => new KeyboardCapture(router);
    public IMouseCapture CaptureMouse() => new MouseCapture();
    public IClipboard OpenClipboard() => new WindowsClipboard();
    public int KeyCode(string name) => (int)Enum.Parse<Keys>(name, true);

    volatile bool locked_;
    public bool Locked => locked_;

    public WindowsPlatform() => SystemEvents.SessionSwitch += (_, e) =>
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
        {
            locked_ = e.Reason == SessionSwitchReason.SessionLock;
        }
    };
}
