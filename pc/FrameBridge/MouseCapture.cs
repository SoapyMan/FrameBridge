using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FrameBridge;

// A low-level mouse hook on a thread of its own, so a busy UI thread can
// never make Windows time the hook out. While capture is on, the PC's
// pointer is parked at the middle of its screen and every movement, wheel
// step and button goes to the Frame instead; when capture ends the pointer
// returns where it was. Buttons follow the same ownership rule as keys: a
// button pressed before capture comes up in Windows, one pressed during it
// comes up on the Frame. Injected input is never captured.
sealed class MouseCapture : IMouseCapture
{
    const int WH_MOUSE_LL = 14;
    const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202,
              WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MBUTTONDOWN = 0x207,
              WM_MBUTTONUP = 0x208, WM_MOUSEWHEEL = 0x20A, WM_XBUTTONDOWN = 0x20B,
              WM_XBUTTONUP = 0x20C, WM_MOUSEHWHEEL = 0x20E, WM_QUIT = 0x12;
    const int LLMHF_INJECTED = 0x1, LLMHF_LOWER_IL_INJECTED = 0x2;
    const ushort BTN_LEFT = 0x110, BTN_RIGHT = 0x111, BTN_MIDDLE = 0x112, BTN_SIDE = 0x113,
                 BTN_EXTRA = 0x114;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public int mouseData, flags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public IntPtr hwnd;
        public int message;
        public IntPtr wParam, lParam;
        public int time;
        public POINT pt;
        public int lPrivate;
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
    [DllImport("user32.dll")]
    static extern int GetMessage(out MSG message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint thread, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")]
    static extern bool SetCursorPos(int x, int y);

    readonly Thread thread_;
    readonly ManualResetEventSlim ready_ = new();
    HookProc? proc_; // kept alive for as long as the hook exists
    IntPtr hook_;
    uint threadId_;
    Exception? failure_;

    readonly object gate_ = new();
    volatile bool capturing_;
    POINT anchor_, home_;
    double restX_, restY_;
    readonly HashSet<ushort> frameButtons_ = new();

    public double Sensitivity { get; set; } = 1.0;
    public bool Capturing => capturing_;

    // Raised on the hook thread: queue and return.
    public event Action<short, short>? Moved;
    public event Action<short, short>? Wheel;
    public event Action<ushort, bool>? Button;

    public MouseCapture()
    {
        thread_ = new Thread(Run) { IsBackground = true, Name = "mouse hook", Priority = ThreadPriority.Highest };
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
        hook_ = SetWindowsHookEx(WH_MOUSE_LL, proc_, GetModuleHandle(null), 0);
        if (hook_ == IntPtr.Zero)
        {
            failure_ = new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx (mouse)");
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

    // Parks the pointer at the middle of the screen it is on (on), or brings
    // it back where it was (off). Buttons the Frame holds come up there
    // through the release-all that the caller sends.
    public void SetCapturing(bool on)
    {
        // SetCursorPos is called outside the lock the hook takes: if Windows
        // passes the move through the hook, the hook must not wait on us.
        POINT target;
        lock (gate_)
        {
            if (on == capturing_)
            {
                return;
            }
            if (on)
            {
                GetCursorPos(out home_);
                var screen = Screen.FromPoint(new Point(home_.X, home_.Y)).Bounds;
                anchor_ = new POINT { X = screen.Left + screen.Width / 2, Y = screen.Top + screen.Height / 2 };
                target = anchor_;
            }
            else
            {
                capturing_ = false;
                frameButtons_.Clear();
                target = home_;
            }
        }
        SetCursorPos(target.X, target.Y);
        if (on)
        {
            lock (gate_)
            {
                restX_ = restY_ = 0;
                capturing_ = true; // only now, so the parking move isn't sent
            }
        }
    }

    IntPtr Callback(int code, IntPtr message, IntPtr data)
    {
        if (code < 0)
        {
            return CallNextHookEx(hook_, code, message, data);
        }
        var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data);
        if ((info.flags & (LLMHF_INJECTED | LLMHF_LOWER_IL_INJECTED)) != 0)
        {
            return CallNextHookEx(hook_, code, message, data);
        }
        var kind = (int)message;
        lock (gate_)
        {
            if (kind == WM_MOUSEMOVE)
            {
                if (!capturing_)
                {
                    return CallNextHookEx(hook_, code, message, data);
                }
                // The pointer never moves while captured, so where Windows
                // would put it, minus where it is, is the movement.
                restX_ += (info.pt.X - anchor_.X) * Sensitivity;
                restY_ += (info.pt.Y - anchor_.Y) * Sensitivity;
                var dx = (int)Math.Truncate(restX_);
                var dy = (int)Math.Truncate(restY_);
                restX_ -= dx;
                restY_ -= dy;
                if (dx != 0 || dy != 0)
                {
                    Moved?.Invoke(Clamp(dx), Clamp(dy));
                }
                return 1;
            }
            if (kind is WM_MOUSEWHEEL or WM_MOUSEHWHEEL)
            {
                if (!capturing_)
                {
                    return CallNextHookEx(hook_, code, message, data);
                }
                var delta = (short)(info.mouseData >> 16);
                if (kind == WM_MOUSEWHEEL)
                {
                    Wheel?.Invoke(delta, 0);
                }
                else
                {
                    Wheel?.Invoke(0, delta);
                }
                return 1;
            }
            var (button, down) = kind switch
            {
                WM_LBUTTONDOWN => (BTN_LEFT, true),
                WM_LBUTTONUP => (BTN_LEFT, false),
                WM_RBUTTONDOWN => (BTN_RIGHT, true),
                WM_RBUTTONUP => (BTN_RIGHT, false),
                WM_MBUTTONDOWN => (BTN_MIDDLE, true),
                WM_MBUTTONUP => (BTN_MIDDLE, false),
                WM_XBUTTONDOWN => ((info.mouseData >> 16) == 1 ? BTN_SIDE : BTN_EXTRA, true),
                WM_XBUTTONUP => ((info.mouseData >> 16) == 1 ? BTN_SIDE : BTN_EXTRA, false),
                _ => ((ushort)0, false),
            };
            if (button == 0)
            {
                return CallNextHookEx(hook_, code, message, data);
            }
            if (down && capturing_)
            {
                frameButtons_.Add(button);
                Button?.Invoke(button, true);
                return 1;
            }
            if (!down && frameButtons_.Remove(button))
            {
                Button?.Invoke(button, false);
                return 1;
            }
            return CallNextHookEx(hook_, code, message, data);
        }
    }

    static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    public void Dispose()
    {
        SetCapturing(false);
        PostThreadMessage(threadId_, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread_.Join(1000);
    }
}
