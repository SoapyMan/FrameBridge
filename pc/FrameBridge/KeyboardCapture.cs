using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FrameBridge;

// A low-level keyboard hook that shows every physical key to the KeyRouter
// and keeps from Windows the ones it takes. Injected input, such as keys a
// streaming host types on this PC for the Frame, is never captured, so
// nothing can loop back. The callback only queues; it never blocks. The hook
// has a thread of its own, so keys don't wait for a busy UI thread.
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

    readonly KeyRouter router_;
    readonly Thread thread_;
    readonly ManualResetEventSlim ready_ = new();
    HookProc? proc_; // kept alive for as long as the hook exists
    IntPtr hook_;
    uint threadId_;
    Exception? failure_;

    public KeyboardCapture(KeyRouter router)
    {
        router_ = router;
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

    IntPtr Callback(int code, IntPtr message, IntPtr data) =>
        code >= 0 && Take(data) ? 1 : CallNextHookEx(hook_, code, message, data);

    // Whether the key is kept from Windows.
    bool Take(IntPtr data)
    {
        var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
        if ((key.flags & LLKHF_INJECTED) != 0)
        {
            return false;
        }
        var scan = key.scanCode & 0xFF;
        // Windows marks the real right Shift extended here, though it has no E0.
        var extended = (key.flags & LLKHF_EXTENDED) != 0 && scan != 0x36;
        return router_.Take(new KeyStroke(
            key.vkCode,
            scan | (extended ? 0x100 : 0) | (key.vkCode << 16),
            ScanCodes.ToEvdev(scan, extended, key.vkCode, router_.IncludeMedia),
            (key.flags & LLKHF_UP) != 0,
            // The keyboard driver's own fake Shift around navigation keys, and
            // the Ctrl Windows adds to AltGr, are not keys.
            Fake: (key.scanCode & 0x200) != 0 || (extended && scan == 0x2A)));
    }

    public void Dispose()
    {
        PostThreadMessage(threadId_, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread_.Join(1000);
    }
}
