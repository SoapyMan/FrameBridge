using System.Runtime.InteropServices;

namespace FrameBridge;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--settings-preview")
        {
            return PreviewSettings();
        }
        if (args.Length == 1 && args[0] == "--indicator-preview")
        {
            var preview = Settings.Load();
            Ui.Load(preview.UiLanguage);
            return CaptureBanner.Preview(preview);
        }
        if (args.Length > 1 || (args.Length == 1 && args[0] != "--setup"))
        {
            Console.Error.WriteLine("usage: FrameBridge [--setup]");
            return 64;
        }
        using var single = Lock();
        if (single == null)
        {
            Console.Error.WriteLine("FrameBridge is already running.");
            return 1;
        }
        var loop = new UiLoop();
        SynchronizationContext.SetSynchronizationContext(loop);
        var settings = Settings.Load();
        Ui.Load(settings.UiLanguage);
        void End(PosixSignalContext signal)
        {
            signal.Cancel = true; // we end by ourselves, with everything released
            loop.Stop();
        }
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, End);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, End);
        using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, End);
        return args.Length == 1 ? SetUp(loop, settings) : Run(loop, settings);
    }

    static int Run(UiLoop loop, Settings settings)
    {
        Log.Write("FrameBridge started");
        using var shell = new ConsoleShell(loop, loop.Stop);
        var platform = new LinuxPlatform(loop, settings);
        settings.CaptureHotkey = Usable(settings.CaptureHotkey, Settings.DefaultCaptureHotkey, platform);
        settings.MouseVrHotkey = Usable(settings.MouseVrHotkey, Settings.DefaultMouseVrHotkey, platform);
        shell.ShowHotkeys(settings);
        using (var bridge = new Bridge(settings, platform, shell, loop))
        {
            shell.Attach(bridge);
            bridge.Start();
            loop.Run();
        }
        Log.Write("FrameBridge stopped");
        return 0;
    }

    // The settings window over the user's settings, changing nothing: no link,
    // no capture, and a running FrameBridge isn't in the way.
    static int PreviewSettings()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var loop = new UiLoop();
        var actions = new PreviewSettingsActions(Settings.Load());
        Ui.Load(actions.Settings.UiLanguage);
        if (!Gtk.Start(loop))
        {
            Console.Error.WriteLine("no screen, or no GTK 3");
            return 1;
        }
        var window = new SettingsWindow(actions, loop);
        window.Closed += loop.Stop;
        var language = actions.Settings.UiLanguage;
        actions.Changed += () =>
        {
            if (language != actions.Settings.UiLanguage)
            {
                language = actions.Settings.UiLanguage;
                Ui.Load(language);
                window.Build();
            }
            window.ShowValues();
        };
        Console.WriteLine($"opened in {watch.ElapsedMilliseconds} ms");
        loop.Run();
        return 0;
    }

    static string Usable(string hotkey, string instead, LinuxPlatform platform)
    {
        try
        {
            if (!Hotkey.Parse(hotkey, platform.KeyCode).SwitchesConsole)
            {
                return hotkey;
            }
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            return hotkey; // empty for none; Bridge says what else is wrong
        }
        Log.Write($"{hotkey} switches the text console, using {instead}");
        return instead;
    }

    static int SetUp(UiLoop loop, Settings settings)
    {
        using var link = new AgentLink(() => settings);
        var view = new ConsoleSetup(settings);
        using var setup = new FrameSetup(settings, link, view);
        var good = false;
        loop.Post(async _ =>
        {
            link.Start();
            good = await view.RunAsync(setup);
            loop.Stop();
        }, null);
        loop.Run();
        return good ? 0 : 1;
    }

    // One per user; the file stays, the lock goes with the process.
    static FileStream? Lock()
    {
        var folder = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime ? runtime : Path.GetTempPath();
        try
        {
            return new FileStream(Path.Combine(folder, "framebridge.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }
}
