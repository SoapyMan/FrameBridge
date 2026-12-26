using System.Diagnostics;

namespace FrameBridge;

// The tray icon with its menu, where the desktop has a tray, the windows and
// the banner. What they say is in the terminal too.
sealed class ConsoleShell : IShell, IIndicator, IDisposable
{
    readonly UiLoop ui_;
    readonly Action exit_;
    Bridge? bridge_;
    SessionBus? bus_;
    Tray? tray_;
    string status_ = "";
    SettingsWindow? settingsWindow_;
    SetupWindow? setupWindow_;
    readonly CaptureBanner banner_;

    public ConsoleShell(UiLoop ui, Action exit)
    {
        (ui_, exit_) = (ui, exit);
        banner_ = new CaptureBanner(ui, (title, text, milliseconds, warning) => SendNotification(bus_, title, text, milliseconds, warning));
    }

    // Before Bridge.Start().
    public void Attach(Bridge bridge)
    {
        bridge_ = bridge;
        bus_ = SessionBus.Open();
        SessionEnd.Watch(bus_, exit_);
        if (bus_ == null)
        {
            return;
        }
        try
        {
            var tray = new Tray(bus_, ui_, State(bridge), Update);
            bus_.Start();
            tray.Register();
            tray_ = tray;
        }
        catch (IOException error)
        {
            Log.Write("tray: " + error.Message);
        }
    }

    // As on Windows.
    TrayState State(Bridge bridge)
    {
        var settings = bridge.Settings;
        var capturing = bridge.Capturing;
        var shell = capturing ? HeadsetIcon.Capturing : bridge.Connected ? HeadsetIcon.Online : HeadsetIcon.Offline;
        var (percent, color) = bridge.Battery is { } battery
            ? (battery.Percent, HeadsetIcon.TextColor(battery, bridge.BatteryLowPercent, bridge.BatteryVeryLowPercent)) : (-1, default);
        return new TrayState(shell, percent, color, bridge.TipText, new TrayItem[]
        {
            new(bridge.StatusText, Enabled: false),
            new(""),
            new(Ui.T(capturing ? "menu.capture.stop" : "menu.capture.start"), () => bridge.SetCapture(!bridge.Capturing),
                bridge.Connected || capturing, capturing, settings.CaptureHotkey),
            new(Ui.T("menu.mouse_vr"), () => bridge.SetMouseInVr(!settings.MouseInVr), true, settings.MouseInVr, settings.MouseVrHotkey),
            new(Ui.T("menu.sleep"), bridge.SleepFrame, bridge.Connected && bridge.HeadsetOff), // never in front of someone's eyes
            new(""),
            new(Ui.T("menu.preferences"), ShowSettings),
            new(Ui.T("menu.setup"), OpenSetup),
            new(Ui.T("menu.reconnect"), bridge.Link.Reconnect),
            new(""),
            new(Ui.T("menu.exit"), exit_),
        });
    }

    void ShowSettings()
    {
        if (bridge_ is not { } bridge)
        {
            return;
        }
        if (settingsWindow_ != null)
        {
            settingsWindow_.Present();
            return;
        }
        if (!Gtk.Start(ui_))
        {
            Say(Settings.FilePath); // no GTK 3: by hand, then
            return;
        }
        settingsWindow_ = new SettingsWindow(bridge, ui_);
        settingsWindow_.Closed += () => settingsWindow_ = null;
    }

    // After the Bridge.
    public void Dispose()
    {
        tray_ = null;
        bus_?.Dispose();
    }

    public IIndicator Indicator => this;
    public IndicatorPosition Position
    {
        get => banner_.Position;
        set => banner_.Position = value;
    }

    public void Update()
    {
        if (bridge_ is not { } bridge)
        {
            return;
        }
        tray_?.Show(State(bridge));
        settingsWindow_?.ShowValues();
        if (bridge.StatusText != status_)
        {
            status_ = bridge.StatusText;
            Say(status_);
        }
    }

    public void ShowHotkeys(Settings settings)
    {
        Say(Ui.T("menu.capture.start") + ": " + settings.CaptureHotkey);
        if (settings.MouseVrHotkey.Length > 0)
        {
            Say(Ui.T("menu.mouse_vr") + ": " + settings.MouseVrHotkey);
        }
    }

    static void Say(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}");
    static void Say(string title, string detail) => Say(detail.Length > 0 ? title + ". " + detail : title);

    public void Notify(string title, string text, int milliseconds, bool warning)
    {
        Say(text);
        SendNotification(bus_, title, text, milliseconds, warning);
    }

    public static void SendNotification(SessionBus? bus, string title, string text, int milliseconds, bool warning)
    {
        // Its text may hold markup, which ours isn't.
        var plain = text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        var icon = HeadsetIcon.Render(warning ? HeadsetIcon.Capturing : HeadsetIcon.Online, -1, default, 64);
        bus?.Call("org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.Notifications", "Notify",
                   "susssasa{sv}i", "FrameBridge", 0, "", title, plain, Array.Empty<string>(), new[]
                   {
                       new object[] { "desktop-entry", new Variant("s", "framebridge") },
                       new object[] { "image-data", new Variant("(iiibiiay)", new object[] { 64, 64, 64 * 4, true, 8, 4, icon.Pixels }) },
                   }, milliseconds);
    }

    public void ShowCapturing(string title, string detail)
    {
        Say(title, detail);
        banner_.ShowCapturing(title, detail);
    }

    public void ShowMessage(string title, string detail, int milliseconds, BannerKind kind)
    {
        Say(title, detail);
        banner_.ShowMessage(title, detail, milliseconds, kind);
    }

    public void Clear() => banner_.Clear();

    public void OpenSetup()
    {
        if (bridge_ is not { } bridge)
        {
            return;
        }
        if (setupWindow_ != null)
        {
            setupWindow_.Present();
            return;
        }
        if (!Gtk.Start(ui_))
        {
            Say("FrameBridge --setup"); // no GTK 3: in a terminal, then
            return;
        }
        setupWindow_ = new SetupWindow(bridge.Settings, bridge.Link, ui_);
        setupWindow_.Closed += changed =>
        {
            setupWindow_ = null;
            if (changed)
            {
                bridge.Link.Reconnect();
            }
            Update();
        };
    }

    public bool OfferSetup(string messageKey)
    {
        if (setupWindow_ != null)
        {
            return false;
        }
        Say(Ui.T(messageKey));
        if (!Gtk.Start(ui_) || Gtk.Ask(IntPtr.Zero, Ui.T(messageKey)))
        {
            OpenSetup();
        }
        return true;
    }

    public void SetAutostart(bool on) => Autostart.Set(on);

    public void LanguageChanged()
    {
        settingsWindow_?.Build();
        Update();
    }
}

// "Set up the Frame…" as questions in the terminal.
sealed class ConsoleSetup : ISetupView
{
    public string Address { get; set; }
    public string User { get; set; }
    public SetupMark Connection { get; private set; }
    Task? chosen_;

    public ConsoleSetup(Settings settings) => (Address, User) = (settings.Host, settings.User);

    public async Task<bool> RunAsync(FrameSetup setup)
    {
        await setup.Begin();
        if (chosen_ != null)
        {
            await chosen_;
        }
        while (Address.Length == 0)
        {
            Console.Write("IP: ");
            if (Console.ReadLine() is not { } typed)
            {
                return false;
            }
            Address = typed.Trim();
        }
        await setup.SetUp();
        return Connection == SetupMark.Ok;
    }

    public void FocusAddress() { }
    public void Update() { }
    public void OfferSshInstall(bool offered) { }
    public Task InstallSshAsync() => Task.CompletedTask;

    public void Show(SetupStep step, SetupMark mark, string detail)
    {
        if (step == SetupStep.Connection)
        {
            Connection = mark;
        }
        if (detail.Length > 0)
        {
            var sign = mark switch { SetupMark.Ok => "+", SetupMark.Warn => "!", SetupMark.Bad => "-", _ => " " };
            Console.WriteLine($"[{sign}] {step}: {detail.Replace("\n", "\n    ")}");
        }
    }

    public void Say(string line) => Console.WriteLine("    " + line);
    public bool Confirm(string text) => Ask(text);

    public bool Ask(string text)
    {
        Console.Write(text + "\n[y/N] ");
        return Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes" or "д" or "да";
    }

    public void Choose(IReadOnlyList<FrameDiscovery.Found> frames, Func<FrameDiscovery.Found, Task> use)
    {
        for (var i = 0; i < frames.Count; ++i)
        {
            Console.WriteLine($"{i + 1}. {frames[i].Name} ({frames[i].Address})");
        }
        Console.Write("> ");
        if (int.TryParse(Console.ReadLine(), out var number) && number >= 1 && number <= frames.Count)
        {
            chosen_ = UseLater(() => use(frames[number - 1]));
        }
    }

    // The search that asked is still running and has to end first.
    static async Task UseLater(Func<Task> use)
    {
        await Task.Yield();
        await use();
    }

    public async Task RunInConsoleAsync(string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info)!;
        await process.WaitForExitAsync();
    }
}
