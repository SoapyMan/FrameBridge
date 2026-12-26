namespace FrameBridge;

// The PC's side of clipboard sync, on the UI thread. Copies made on the PC go
// to the Frame unless a password manager marked them private; text from the
// Frame is put on the PC clipboard. Neither direction echoes the other.
// Contents are never logged.
sealed class ClipboardSync
{
    readonly IClipboard clipboard_;
    readonly Action<string> send_;
    string? fromFrame_; // last text the Frame gave us, so its own update is not sent back

    ClipboardMode mode_;

    public ClipboardMode Mode
    {
        get => mode_;
        set
        {
            mode_ = value;
            clipboard_.Watching = value is ClipboardMode.ToFrame or ClipboardMode.Both;
        }
    }

    public ClipboardSync(IClipboard clipboard, Action<string> send)
    {
        clipboard_ = clipboard;
        send_ = send;
        clipboard_.Changed += () =>
        {
            if (Mode is ClipboardMode.ToFrame or ClipboardMode.Both)
            {
                SendCurrent(false);
            }
        };
    }

    // `explicitly`: the user asked from the menu, so the echo check is skipped.
    public void SendCurrent(bool explicitly)
    {
        var privacy = clipboard_.Privacy;
        if (privacy == ClipboardPrivacy.Private || (privacy == ClipboardPrivacy.OptOut && !explicitly))
        {
            return; // a password or similar: stays on the PC
        }
        var text = clipboard_.Text;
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
        if (Mode is not (ClipboardMode.ToPc or ClipboardMode.Both) || text.Length == 0)
        {
            return;
        }
        fromFrame_ = text;
        if (!clipboard_.SetText(text))
        {
            Log.Write("clipboard: the PC clipboard stayed busy, text from the Frame dropped");
        }
    }
}
