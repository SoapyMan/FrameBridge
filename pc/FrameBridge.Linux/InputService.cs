using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace FrameBridge;

// The program's side of framebridge-input, the service that may read the
// keyboard and the mouse (pc/linux-input/input_protocol.h has the messages).
// It shows us only our hotkeys, and everything while we capture. What it
// sends arrives on a thread of its own; we ask on the UI thread, whose
// heartbeat it wants: should that thread hang, the desktop gets its keyboard
// back.
sealed class InputService : IDisposable
{
    const string SocketPath = "/run/framebridge-input.sock";
    const int Version = 1;
    const uint Watch = 1, Capture = 2, Alive = 3, Return = 4;
    const uint Hello = 101, HotkeyPressed = 102, Captured = 103, KeyEvent = 104, Motion = 105, ButtonEvent = 106, WheelEvent = 107;
    const int Keyboard = 1, Pointer = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public uint Type;
        public int A, B, C;
    }

    readonly SynchronizationContext ui_;
    readonly KeyRouter router_;
    readonly LinuxMouse mouse_;
    readonly UiTimer alive_;
    readonly CancellationTokenSource stop_ = new();
    readonly Thread thread_;
    volatile Socket? socket_;
    int asked_;       // what we asked to capture last
    bool syncing_;    // a Sync() is on its way

    public InputService(KeyRouter router, LinuxMouse mouse, SynchronizationContext ui)
    {
        router_ = router;
        mouse_ = mouse;
        ui_ = ui;
        alive_ = new UiTimer(ui, TimeSpan.FromMilliseconds(500), () => Send(Alive));
        router_.Changed += SyncSoon;
        mouse_.Changed += SyncSoon;
        thread_ = new Thread(Run) { IsBackground = true, Name = "input service" };
        thread_.Start();
    }

    // Keyboard and mouse are turned on one after the other: asked for at once.
    void SyncSoon()
    {
        if (!syncing_)
        {
            syncing_ = true;
            ui_.Post(_ =>
            {
                syncing_ = false;
                Sync();
            }, null);
        }
    }

    void Sync()
    {
        Send(Watch);
        foreach (var hotkey in router_.Hotkeys)
        {
            var modifiers = (hotkey.Ctrl ? 1 : 0) | (hotkey.Alt ? 2 : 0) | (hotkey.Shift ? 4 : 0) | (hotkey.Win ? 8 : 0);
            Send(Watch, modifiers, KeyTable.Evdev(hotkey.Vk));
        }
        var wanted = (router_.Capturing ? Keyboard : 0) | (mouse_.Capturing ? Pointer : 0);
        if (wanted == asked_)
        {
            return;
        }
        asked_ = wanted;
        if (wanted != 0 && socket_ == null)
        {
            router_.LoseCapture("capture.no_service");
            return;
        }
        Send(Capture, wanted);
        if (wanted != 0)
        {
            alive_.Start();
        }
        else
        {
            alive_.Stop();
        }
    }

    void Send(uint type, int a = 0, int b = 0)
    {
        var message = new Message { Type = type, A = a, B = b };
        try
        {
            socket_?.Send(MemoryMarshal.AsBytes(new ReadOnlySpan<Message>(ref message)));
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            // Run() notices the end too.
        }
    }

    void Run()
    {
        var told = false;
        while (!stop_.IsCancellationRequested)
        {
            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint(SocketPath));
                Serve(socket, ref told);
            }
            catch (Exception error) when (error is SocketException or ObjectDisposedException)
            {
                if (!told && !stop_.IsCancellationRequested)
                {
                    told = true;
                    Log.Write("input: no framebridge-input service: " + error.Message);
                }
            }
            if (socket_ != null)
            {
                socket_ = null;
                router_.LoseCapture("capture.no_service");
            }
            stop_.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
        }
    }

    void Serve(Socket socket, ref bool told)
    {
        var message = new Message();
        var bytes = MemoryMarshal.AsBytes(new Span<Message>(ref message));
        while (socket.Receive(bytes) == bytes.Length)
        {
            switch (message.Type)
            {
            case Hello when message.A != Version:
                Log.Write("input: framebridge-input is of another version");
                return;
            case Hello:
                told = false;
                Log.Write("input: connected to framebridge-input");
                socket_ = socket;
                ui_.Post(_ =>
                {
                    asked_ = 0; // it knows nothing of what the one before was asked
                    Sync();
                }, null);
                break;
            case HotkeyPressed:
                PressHotkey(message.A, message.B);
                break;
            case Captured when message.A == 0 && message.B != 0:
                Log.Write("input: capture refused or ended, reason " + message.B);
                router_.LoseCapture(message.B switch { 1 => "capture.locked", 3 => "capture.no_device", _ => "capture.failed" });
                break;
            case KeyEvent:
                Press(message.A, message.B != 0);
                break;
            case Motion:
                mouse_.OnMotion(message.A, message.B);
                break;
            case ButtonEvent:
                mouse_.OnButton((ushort)message.A, message.B != 0);
                break;
            case WheelEvent:
                mouse_.OnWheel(message.A, message.B);
                break;
            }
        }
    }

    void Press(int code, bool down)
    {
        var stroke = new KeyStroke(KeyTable.Vk(code), code, KeyTable.ForFrame(code, router_.IncludeMedia), !down);
        if (!router_.Take(stroke))
        {
            Send(Return, code, down ? 1 : 0); // the volume, say: only media keys come through
        }
    }

    // The hotkey as the router expects it, all of it: the keys themselves the
    // service keeps to itself, and it captures only once they are up.
    void PressHotkey(int modifiers, int code)
    {
        var held = new[] { (1, 29), (2, 56), (4, 42), (8, 125) }.Where(key => (modifiers & key.Item1) != 0).Select(key => key.Item2)
                                                                .Append(code).ToArray();
        foreach (var key in held)
        {
            router_.Take(new KeyStroke(KeyTable.Vk(key), key, 0, false));
        }
        foreach (var key in held.Reverse())
        {
            router_.Take(new KeyStroke(KeyTable.Vk(key), key, 0, true));
        }
    }

    public void Dispose()
    {
        router_.Changed -= SyncSoon;
        mouse_.Changed -= SyncSoon;
        alive_.Dispose();
        stop_.Cancel();
        socket_?.Dispose(); // the service gives everything back at once
        thread_.Join(1000);
    }
}

// The mouse as the service hands it over: InputService feeds it.
sealed class LinuxMouse : IMouseCapture
{
    double restX_, restY_;

    public double Sensitivity { get; set; } = 1.0;
    public bool Capturing { get; private set; }
    public event Action? Changed;
    public event Action<short, short>? Moved;
    public event Action<short, short>? Wheel;
    public event Action<ushort, bool>? Button;

    public void SetCapturing(bool on)
    {
        if (on != Capturing)
        {
            Capturing = on;
            Changed?.Invoke();
        }
    }

    // In 1/256 of a pixel; what is less than one is kept for the next time.
    public void OnMotion(int x, int y)
    {
        restX_ += x / 256.0 * Sensitivity;
        restY_ += y / 256.0 * Sensitivity;
        var dx = Math.Truncate(restX_);
        var dy = Math.Truncate(restY_);
        restX_ -= dx;
        restY_ -= dy;
        if (dx != 0 || dy != 0)
        {
            Moved?.Invoke(Clamp(dx), Clamp(dy));
        }
    }

    public void OnButton(ushort code, bool down) => Button?.Invoke(code, down);
    public void OnWheel(int up, int right) => Wheel?.Invoke(Clamp(up), Clamp(right));

    static short Clamp(double value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    public void Dispose() => SetCapturing(false);
}
