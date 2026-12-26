namespace FrameBridge;

// The core's way to Linux.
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
    public IClipboard OpenClipboard() => new ClipboardHelper(ui_);
    public int KeyCode(string name) => KeyTable.ByName(name);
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
