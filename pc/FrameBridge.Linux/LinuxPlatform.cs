namespace FrameBridge;

// The core's way to Linux. The clipboard and the desktop's layouts aren't
// there yet: the Frame then keeps its own of both.
sealed class LinuxPlatform : IPlatform
{
    readonly SynchronizationContext ui_;
    readonly LinuxMouse mouse_ = new();

    public LinuxPlatform(SynchronizationContext ui) => ui_ = ui;

    public ILayouts Layouts { get; } = new NoLayouts();
    public IDisposable CaptureKeyboard(KeyRouter router) => new InputService(router, mouse_, ui_);
    public IMouseCapture CaptureMouse() => mouse_;
    public IClipboard OpenClipboard() => new NoClipboard();
    public int KeyCode(string name) => KeyTable.ByName(name);

    sealed class NoLayouts : ILayouts
    {
        public IReadOnlyList<KeyboardLayout> Installed() => Array.Empty<KeyboardLayout>();
        public KeyboardLayout? Current() => null;
        public void Activate(KeyboardLayout layout) { }
    }

    sealed class NoClipboard : IClipboard
    {
        public event Action? Changed { add { } remove { } }
        public ClipboardPrivacy Privacy => ClipboardPrivacy.None;
        public string? Text => null;
        public bool SetText(string text) => false;
        public bool SetPicture(byte[] png) => false;
        public void Dispose() { }
    }
}

// The UI thread without a window toolkit: does what is posted to it, in order.
sealed class UiLoop : SynchronizationContext
{
    readonly System.Collections.Concurrent.BlockingCollection<Action> work_ = new();

    public override void Post(SendOrPostCallback action, object? state)
    {
        try
        {
            work_.Add(() => action(state));
        }
        catch (InvalidOperationException)
        {
            // The program is ending.
        }
    }

    public void Run()
    {
        foreach (var action in work_.GetConsumingEnumerable())
        {
            action();
        }
    }

    public void Stop() => work_.CompleteAdding();
}
