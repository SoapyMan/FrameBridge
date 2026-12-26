using System.Diagnostics;

namespace FrameBridge;

// Tells in the terminal what the tray and the banners show on Windows.
sealed class ConsoleShell : IShell, IIndicator
{
    string status_ = "";

    public Bridge? Bridge { get; set; }
    public IIndicator Indicator => this;
    public IndicatorPosition Position { get; set; }

    public void Update()
    {
        if (Bridge is { } bridge && bridge.StatusText != status_)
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

    public void Notify(string title, string text, int milliseconds, bool warning) => Say(text);
    public void ShowCapturing(string title, string detail) => Say(title, detail);
    public void ShowMessage(string title, string detail, int milliseconds, bool warning) => Say(title, detail);
    public void Clear() { }
    public RgbaImage? RenderForVr(string title, string detail, bool calm) => null;
    public void OpenSetup() => Say("FrameBridge --setup");

    public bool OfferSetup(string messageKey)
    {
        Say(Ui.T(messageKey));
        OpenSetup();
        return true;
    }

    public void SetAutostart(bool on) { }
    public void LanguageChanged() { }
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
