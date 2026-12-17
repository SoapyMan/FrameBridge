using System.Runtime.InteropServices;

namespace FrameBridge;

// The PC's side of clipboard sync, on the UI thread. Copies made on the PC go
// to the Frame unless a password manager marked them private; text from the
// Frame is put on the PC clipboard. Neither direction echoes the other.
// Contents are never logged.
sealed class ClipboardSync : NativeWindow, IDisposable
{
    const int WM_CLIPBOARDUPDATE = 0x031D;
    static readonly IntPtr HWND_MESSAGE = new(-3);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")]
    static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")]
    static extern bool IsClipboardFormatAvailable(uint format);

    // Formats that password managers and Windows' own privacy flags add to a
    // copy that must stay on this machine.
    static readonly uint[] PrivateFormats =
    {
        RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),
        RegisterClipboardFormat("Clipboard Viewer Ignore"),
    };
    static readonly uint[] OptOutFormats =
    {
        RegisterClipboardFormat("CanIncludeInClipboardHistory"),
        RegisterClipboardFormat("CanUploadToCloudClipboard"),
    };

    readonly Action<string> send_;
    string? fromFrame_; // last text the Frame gave us, so its own update is not sent back
    bool setting_;

    public ClipboardMode Mode { get; set; }

    public ClipboardSync(Action<string> send)
    {
        send_ = send;
        CreateHandle(new CreateParams { Parent = HWND_MESSAGE });
        AddClipboardFormatListener(Handle);
    }

    bool SendsToFrame => Mode is ClipboardMode.ToFrame or ClipboardMode.Both;
    bool TakesFromFrame => Mode is ClipboardMode.ToPc or ClipboardMode.Both;

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WM_CLIPBOARDUPDATE && !setting_ && SendsToFrame &&
            GetClipboardOwner() != Handle)
        {
            SendCurrent(false);
        }
        base.WndProc(ref message);
    }

    // `explicitly`: the user asked from the menu, so the echo check is skipped.
    public void SendCurrent(bool explicitly)
    {
        if (PrivateFormats.Any(IsClipboardFormatAvailable) ||
            (OptOutFormats.Any(IsClipboardFormatAvailable) && !explicitly))
        {
            return; // a password or similar: stays on the PC
        }
        var text = Read();
        if (string.IsNullOrEmpty(text) || (!explicitly && text == fromFrame_))
        {
            return;
        }
        if (System.Text.Encoding.UTF8.GetByteCount(text) > Protocol.MaxClipboardBytes)
        {
            Log.Write("clipboard: copy larger than 1 MiB not sent");
            return;
        }
        send_(text);
    }

    public void FromFrame(string text)
    {
        if (!TakesFromFrame || text.Length == 0)
        {
            return;
        }
        fromFrame_ = text;
        setting_ = true;
        try
        {
            for (var attempt = 0; attempt < 5; ++attempt)
            {
                try
                {
                    Clipboard.SetText(text);
                    return;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(30); // another program holds the clipboard open
                }
            }
            Log.Write("clipboard: the PC clipboard stayed busy, text from the Frame dropped");
        }
        finally
        {
            setting_ = false;
        }
    }

    static string? Read()
    {
        for (var attempt = 0; attempt < 5; ++attempt)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (ExternalException)
            {
                Thread.Sleep(30);
            }
        }
        return null;
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }
}
