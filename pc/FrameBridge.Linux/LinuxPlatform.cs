namespace FrameBridge;

// The core's way to Linux. The clipboard isn't there yet: the Frame keeps
// its own.
sealed class LinuxPlatform : IPlatform
{
    readonly SynchronizationContext ui_;
    readonly Settings settings_;
    readonly LinuxMouse mouse_ = new();

    public LinuxPlatform(SynchronizationContext ui, Settings settings) => (ui_, settings_) = (ui, settings);

    public ILayouts Layouts { get; } = new KdeLayouts();

    public IDisposable CaptureKeyboard(KeyRouter router)
    {
        // Unless the user set another, the keys that switch languages here.
        // Not saved, so that a change in KDE counts at the next start.
        if (settings_.LanguageHotkey == new Settings().LanguageHotkey && KdeLayouts.Hotkey() is { } hotkey)
        {
            router.SetLanguageHotkey(hotkey);
        }
        return new InputService(router, mouse_, ui_);
    }

    public IMouseCapture CaptureMouse() => mouse_;
    public IClipboard OpenClipboard() => new NoClipboard();
    public int KeyCode(string name) => KeyTable.ByName(name);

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
