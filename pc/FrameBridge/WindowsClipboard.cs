using System.Runtime.InteropServices;

namespace FrameBridge;

// The Windows clipboard, watched through a message-only window on the UI
// thread. Contents are never logged.
sealed class WindowsClipboard : NativeWindow, IClipboard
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

    bool setting_;

    public event Action? Changed;
    public bool Watching { set { } } // Windows tells of copies without anyone reading them

    public WindowsClipboard()
    {
        CreateHandle(new CreateParams { Parent = HWND_MESSAGE });
        AddClipboardFormatListener(Handle);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WM_CLIPBOARDUPDATE && !setting_ && GetClipboardOwner() != Handle)
        {
            Changed?.Invoke();
        }
        base.WndProc(ref message);
    }

    public ClipboardPrivacy Privacy =>
        PrivateFormats.Any(IsClipboardFormatAvailable) ? ClipboardPrivacy.Private
        : OptOutFormats.Any(IsClipboardFormatAvailable) ? ClipboardPrivacy.OptOut
                                                       : ClipboardPrivacy.None;

    public bool SetText(string text)
    {
        setting_ = true;
        try
        {
            for (var attempt = 0; attempt < 5; ++attempt)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(30); // another program holds the clipboard open
                }
            }
            return false;
        }
        finally
        {
            setting_ = false;
        }
    }

    public bool SetPicture(byte[] png)
    {
        try
        {
            using var stream = new MemoryStream(png);
            using var picture = new Bitmap(stream);
            var data = new DataObject();
            data.SetImage(picture);
            data.SetData("PNG", false, stream); // as it came, for programs that take it
            Clipboard.SetDataObject(data, true, 5, 50);
            return true;
        }
        catch (Exception error) when (error is ExternalException or ArgumentException)
        {
            Log.Write("screenshot not on the clipboard: " + error.Message);
            return false;
        }
    }

    public string? Text
    {
        get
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
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }
}
