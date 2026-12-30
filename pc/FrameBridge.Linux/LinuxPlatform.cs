namespace FrameBridge;

// The core's way to Linux.
sealed class LinuxPlatform : IPlatform
{
    readonly SynchronizationContext ui_;
    readonly Settings settings_;
    readonly LinuxMouse mouse_ = new();

    public LinuxPlatform(SynchronizationContext ui, Settings settings) => (ui_, settings_) = (ui, settings);

    public ILayouts Layouts { get; } = new KdeLayouts();
    public ISoundOutputs? Sound => null;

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
    public bool Locked => Login.Locked();
}

// The UI thread without a window toolkit: does what is posted to it, in order.
sealed class UiLoop : SynchronizationContext
{
    readonly System.Collections.Concurrent.BlockingCollection<Action> work_ = new();
    volatile Action<Action>? wake_;

    public override void Post(SendOrPostCallback action, object? state)
    {
        try
        {
            work_.Add(() => action(state));
        }
        catch (InvalidOperationException)
        {
            return; // the program is ending
        }
        wake_?.Invoke(Drain);
    }

    // `run` is a window toolkit's own loop, which takes over once the current
    // work is done; `wake` makes it call what it gets, on the UI thread. That
    // works at once, for a loop within that work: a question to the user.
    public void RunWithin(Action run, Action<Action> wake)
    {
        Post(_ =>
        {
            try
            {
                run();
            }
            finally
            {
                wake_ = null;
            }
        }, null);
        wake_ = wake;
    }

    void Drain()
    {
        while (work_.TryTake(out var action))
        {
            action();
        }
    }

    public void Run()
    {
        foreach (var action in work_.GetConsumingEnumerable())
        {
            action();
        }
    }

    public bool Stopped => work_.IsAddingCompleted;

    public void Stop()
    {
        work_.CompleteAdding();
        wake_?.Invoke(Drain);
    }
}
