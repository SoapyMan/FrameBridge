namespace FrameBridge;

// A hidden top-level window through which Windows and the installer ask
// FrameBridge to exit: a tray program has no other window to ask, and closing
// the tray icon's own leaves the process running without an icon. The
// installer finds it by its title (packaging/windows/FrameBridge.iss).
sealed class ControlWindow : NativeWindow
{
    public const string Title = "FrameBridge.Control";
    const int WM_CLOSE = 0x0010;
    const int WM_QUERYENDSESSION = 0x0011;
    const int WM_ENDSESSION = 0x0016;

    readonly Action exit_;

    public ControlWindow(Action exit)
    {
        exit_ = exit;
        CreateHandle(new CreateParams { Caption = Title }); // no WS_VISIBLE: never shown
    }

    protected override void WndProc(ref Message message)
    {
        switch (message.Msg)
        {
        case WM_CLOSE:
            exit_();
            return;
        case WM_QUERYENDSESSION:
            message.Result = 1;
            return;
        case WM_ENDSESSION:
            if (message.WParam != IntPtr.Zero)
            {
                exit_(); // signing out, or an installer replacing the program
            }
            return;
        }
        base.WndProc(ref message);
    }
}
