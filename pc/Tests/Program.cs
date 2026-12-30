using FrameBridge;

// Each test throws when a rule doesn't hold; the exit code is the number of
// those that did.
var tests = new (string Name, Action Run)[]
{
    ("a key goes where it was pressed", KeyOwnership),
    ("the hotkey reaches neither side", CaptureHotkey),
    ("alt+shift switches language, with another key it doesn't", LanguagePair),
    ("win+space swallows only the space", LanguageSpace),
    ("print screen takes a picture while capturing", PrintScreen),
    ("fake keys are nobody's", FakeKeys),
    ("the platform learns of hotkeys and capture", RouterChanges),
    ("hotkeys are read from text", HotkeyText),
    ("kde's layouts are read", KdeLayoutList),
    ("kde's keys for switching languages are read", KdeLanguageKeys),
    ("banners are drawn, with every character of theirs", Banners),
    ("the headset icon shows the battery", HeadsetIcons),
    ("d-bus types and hotkeys are split", BusTypes),
    ("the tray answers over d-bus", TrayOverBus),
    ("a command runs in whatever terminal there is", Terminals),
    ("autostart names the program as desktops read it", AutostartEntry),
    ("the interface follows the system's language", SystemLanguage),
    ("the end of the desktop session is seen", DisplayGone),
    ("a copy goes to the frame, its own text doesn't come back", ClipboardEcho),
    ("private copies stay on the pc", ClipboardPrivate),
    ("a frame on the network can't name itself into ssh's arguments", NetworkNames),
    ("sound leaves the headset with the wearer and comes back", SoundFollows),
    ("waiting mouse moves are joined, keys keep their order", Batches),
};
var failed = 0;
foreach (var (name, run) in tests)
{
    try
    {
        run();
        Console.WriteLine("ok      " + name);
    }
    catch (Exception error)
    {
        ++failed;
        Console.WriteLine("FAILED  " + name + ": " + error.Message);
    }
}
return failed;

static void Same<T>(T expected, T got, string what)
{
    if (!EqualityComparer<T>.Default.Equals(expected, got))
    {
        throw new Exception($"{what}: expected {expected}, got {got}");
    }
}

static void NetworkNames()
{
    Same("steamframe", FrameDiscovery.Instance(Announcement("steamframe")), "a frame's name");
    foreach (var name in new[] { "a\\\" -oProxyCommand=x \\\"", "-oProxyCommand=x", "a b", "a\nb", "a\"b" })
    {
        Same(null, FrameDiscovery.Instance(Announcement(name)), "the name " + name);
        Same(false, FrameDiscovery.IsUser(name), "the user " + name);
        var settings = new Settings { FrameName = name };
        Same(false, settings.HostKeyOptions().Any(option => option.Contains(name)), "saved, the name " + name);
    }
    Same(true, FrameDiscovery.IsUser("steamos"), "the user steamos");
    var whole = Announcement("steamframe");
    for (var length = 0; length < whole.Length; ++length)
    {
        FrameDiscovery.Instance(whole.AsSpan(0, length)); // cut short, it doesn't throw
    }
    for (var at = 0; at < whole.Length; ++at)
    {
        var broken = whole.ToArray();
        broken[at] = 0xBF;
        FrameDiscovery.Instance(broken);
    }
}

// An mDNS answer of the devkit service by that name.
static byte[] Announcement(string name)
{
    static IEnumerable<byte> Label(string text) => System.Text.Encoding.UTF8.GetBytes(text).Prepend((byte)System.Text.Encoding.UTF8.GetByteCount(text));
    var service = new[] { "_steamos-devkit", "_tcp", "local" }.SelectMany(Label).Append((byte)0).ToArray();
    var target = Label(name).Concat(service).ToArray();
    return new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0 }.Concat(service)
        .Concat(new byte[] { 0, 12, 0, 1, 0, 0, 0, 120, 0, (byte)target.Length }).Concat(target).ToArray();
}

static void KeyOwnership()
{
    var keys = new Keys();
    Same(false, keys.Down(Keys.A), "a press before capture is taken");
    keys.Router.SetCapturing(true);
    Same(false, keys.Up(Keys.A), "its release after capture began is taken");
    Same(true, keys.Down(Keys.A), "a press while capturing is taken");
    Same(true, keys.Down(Keys.A), "its repeat is taken");
    keys.Router.SetCapturing(false);
    Same(true, keys.Up(Keys.A), "its release after capture ended is taken");
    Same("+30 -30", keys.Sent, "what the frame got");
}

static void CaptureHotkey()
{
    var keys = new Keys();
    keys.Router.SetHotkey(new Hotkey(true, true, false, false, Keys.F12));
    keys.Router.HotkeyPressed += () => keys.Router.SetCapturing(!keys.Router.Capturing);
    keys.Down(Keys.Ctrl);
    keys.Down(Keys.Alt);
    Same(true, keys.Down(Keys.F12), "the hotkey is taken");
    Same(true, keys.Router.Capturing, "capture is on");
    Same(true, keys.Up(Keys.F12), "its release is taken");
    Same(false, keys.Up(Keys.Alt), "alt held from before is taken");
    Same(false, keys.Up(Keys.Ctrl), "ctrl held from before is taken");
    Same("", keys.Sent, "what the frame got");
}

static void LanguagePair()
{
    var keys = new Keys();
    var switched = 0;
    keys.Router.LanguageSwitched += () => ++switched;
    keys.Router.SetCapturing(true);
    keys.Down(Keys.Alt);
    keys.Down(Keys.Shift);
    keys.Up(Keys.Shift);
    keys.Up(Keys.Alt);
    Same(1, switched, "switches after alt+shift");
    keys.Down(Keys.Alt);
    keys.Down(Keys.Shift);
    keys.Down(Keys.A);
    keys.Up(Keys.A);
    keys.Up(Keys.Shift);
    keys.Up(Keys.Alt);
    Same(1, switched, "switches after alt+shift+a");
}

static void LanguageSpace()
{
    var keys = new Keys();
    var switched = 0;
    keys.Router.LanguageSwitched += () => ++switched;
    keys.Router.SetLanguageHotkey("win+space");
    keys.Router.SetCapturing(true);
    keys.Down(Keys.Win);
    keys.Down(Keys.Space);
    keys.Up(Keys.Space);
    keys.Up(Keys.Win);
    Same(1, switched, "switches");
    Same("+125 -125", keys.Sent, "what the frame got");
}

static void PrintScreen()
{
    var keys = new Keys();
    var pictures = "";
    keys.Router.ScreenshotPressed += shift => pictures += shift ? "S" : "s";
    keys.Router.TakesScreenshots = true;
    Same(false, keys.Down(Keys.PrintScreen), "it is taken without capture");
    keys.Up(Keys.PrintScreen);
    keys.Router.SetCapturing(true);
    keys.Down(Keys.PrintScreen);
    keys.Up(Keys.PrintScreen);
    Same("s", pictures, "pictures");
    Same("", keys.Sent, "what the frame got");
}

static void FakeKeys()
{
    var keys = new Keys();
    Same(false, keys.Router.Take(new KeyStroke(Keys.Shift, 1, 42, Up: false, Fake: true)), "taken without capture");
    keys.Router.SetCapturing(true);
    Same(true, keys.Router.Take(new KeyStroke(Keys.Shift, 1, 42, Up: true, Fake: true)), "taken while capturing");
    Same("", keys.Sent, "what the frame got");
}

static void RouterChanges()
{
    var keys = new Keys();
    var changes = 0;
    var lost = "";
    keys.Router.Changed += () => ++changes;
    keys.Router.CaptureLost += reason => lost = reason;
    var hotkey = new Hotkey(true, true, false, false, Keys.F12);
    keys.Router.SetHotkey(hotkey);
    keys.Router.SetMouseVrHotkey(null);
    Same(1, keys.Router.Hotkeys.Count, "hotkeys");
    Same(hotkey, keys.Router.Hotkeys[0], "the hotkey");
    keys.Router.HotkeysPaused = true;
    Same(0, keys.Router.Hotkeys.Count, "hotkeys while one is recorded");
    keys.Router.SetCapturing(true);
    Same(4, changes, "changes");
    keys.Router.LoseCapture("why");
    Same("why", lost, "the reason");
}

static void HotkeyText()
{
    int Code(string name) => name == "F12" ? Keys.F12 : throw new ArgumentException(name);
    Same(new Hotkey(true, true, false, false, Keys.F12), Hotkey.Parse("Ctrl + alt+F12", Code), "the hotkey");
    Same(true, Hotkey.Parse("Ctrl+Alt+F12", Code).SwitchesConsole, "ctrl+alt+f12 switches the console");
    Same(false, Hotkey.Parse("Ctrl+Super+F12", Code).SwitchesConsole, "ctrl+super+f12 doesn't");
    try
    {
        Hotkey.Parse("Ctrl+Alt", Code);
    }
    catch (FormatException)
    {
        return;
    }
    throw new Exception("one without a key was accepted");
}

static void KdeLayoutList()
{
    const string answer = """{"type":"a(sss)","data":[[["us","","English (US)"],["ru","рус","Russian"],["de","",""]]]}""";
    var plain = KdeLayouts.ParseList(answer, "");
    Same(3, plain.Count, "three layouts");
    Same(new KeyboardLayout(0, "us", "US"), plain[0], "one without a label");
    Same(new KeyboardLayout(1, "ru", "РУС"), plain[1], "one with a label");
    var chosen = KdeLayouts.ParseList(answer, "[Layout]\nLayoutList=us,ru,de\nVariantList=,phonetic,\n");
    Same("us", chosen[0].Xkb, "no variant");
    Same("ru(phonetic)", chosen[1].Xkb, "a variant");
    Same("de", chosen[2].Xkb, "an empty variant at the end");
    Same("ru", KdeLayouts.ParseList(answer, "[Layout]\nLayoutList=us,fr\nVariantList=,azerty\n")[1].Xkb, "another list's variant");
    Same(1, KdeLayouts.ParseIndex("""{"type":"u","data":[1]}"""), "the current one");
}

static void KdeLanguageKeys()
{
    static string Keys(string keys) => $"[kwin]\nSwitch to Next Keyboard Layout=Alt+Shift,none,\n\n" +
                                       $"[KDE Keyboard Layout Switcher]\nSwitch to Next Keyboard Layout={keys},Meta+Alt+K,Next\n";
    Same("ctrl+shift", KdeLayouts.ParseHotkey(Keys("Ctrl+Shift"), ""), "ctrl+shift");
    Same("alt+shift", KdeLayouts.ParseHotkey(Keys("Alt+Shift"), ""), "alt+shift");
    Same("win+space", KdeLayouts.ParseHotkey(Keys(@"Meta+Alt+K\tMeta+Space"), ""), "the second of two");
    Same(null, KdeLayouts.ParseHotkey(Keys("Meta+Alt+K"), ""), "one the router doesn't know");
    Same("ctrl+shift", KdeLayouts.ParseHotkey(Keys("none"), "[Layout]\nOptions=caps:none,grp:ctrl_shift_toggle\n"), "xkb's own");
    Same(null, KdeLayouts.ParseHotkey("", ""), "no kde");
}

static void Banners()
{
    var core = typeof(VrBanner).Assembly;
    foreach (var name in core.GetManifestResourceNames().Where(name => name.StartsWith("lang.")))
    {
        using var file = core.GetManifestResourceStream(name)!;
        var words = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(file)!
            .Where(word => word.Key.Split('.')[0] is "banner" or "battery" or "console").Select(word => word.Value);
        Same("", VrBanner.Missing(string.Concat(words)), "characters the font lacks in " + name);
    }
    var picture = VrBanner.Render("Клавиатура", "Ctrl+Alt+F12", BannerKind.Capture);
    int Alpha(int x, int y) => picture.Pixels[(y * picture.Width + x) * 4 + 3];
    Same(picture.Width * picture.Height * 4, picture.Pixels.Length, "its size");
    Same(0, Alpha(0, 0), "the corner is clear");
    Same(255, Alpha(5, picture.Height / 2), "the stripe is solid");
    Same(240, Alpha(picture.Width - 5, picture.Height / 2), "the plate isn't quite");
    string Stripe(BannerKind kind)
    {
        var one = VrBanner.Render("a", "", kind);
        return Convert.ToHexString(one.Pixels, (one.Height / 2 * one.Width + 5) * 4, 4);
    }
    var kinds = new[] { BannerKind.Capture, BannerKind.Released, BannerKind.Message };
    Same(3, kinds.Select(Stripe).Distinct().Count(), "capture, release and messages differ in color");
    Same(true, picture.Pixels.Chunk(4).Any(pixel => pixel[0] == 255 && pixel[2] == 255), "white letters");
    Same(true, VrBanner.Render("Клавиатура, клавиатура", "", BannerKind.Capture).Width > picture.Width, "a longer title is wider");
}

static void HeadsetIcons()
{
    foreach (var size in new[] { 16, 22, 64 })
    {
        var plain = HeadsetIcon.Render(HeadsetIcon.Online, -1, default, size);
        Rgb At(RgbaImage picture, int x, int y) =>
            new(picture.Pixels[(y * size + x) * 4], picture.Pixels[(y * size + x) * 4 + 1], picture.Pixels[(y * size + x) * 4 + 2]);
        Same(0, plain.Pixels[3], "the corner is clear");
        Same(HeadsetIcon.Online, At(plain, size / 2, size / 2), "the shell");
        var white = new Rgb(255, 255, 255);
        var full = HeadsetIcon.Render(HeadsetIcon.Online, 100, white, size);
        Same(HeadsetIcon.Online, At(full, 0, size / 2), "the rim");
        Same(true, Enumerable.Range(0, size * size).Any(i => At(full, i % size, i / size) is { R: > 200, G: > 200 }), "digits");
        Same(true, Enumerable.Range(1, size - 2).All(y => At(full, 0, y) != white && At(full, size - 1, y) != white), "100 fits");
    }
    Same(true, HeadsetIcon.TextColor(new Battery(9, BatteryState.Discharging, false), 20, 10) !=
               HeadsetIcon.TextColor(new Battery(9, BatteryState.Charging, true), 20, 10), "charging looks different");
}

static void BusTypes()
{
    Same("i a{sv} av", string.Join(' ', SessionBus.Split("ia{sv}av")), "a menu line");
    Same("s a(iiay) aai (s(ii)) v", string.Join(' ', SessionBus.Split("sa(iiay)aai(s(ii))v")), "nested ones");
    Same("Control Super F", string.Join(' ', Tray.Shortcut("Ctrl+Super+F")), "a hotkey");
}

static void AutostartEntry()
{
    static string Exec(string program) => Autostart.Entry(program).Split('\n').Single(line => line.StartsWith("Exec="));
    Same("Exec=\"/opt/frame bridge/FrameBridge\"", Exec("/opt/frame bridge/FrameBridge"), "a space");
    Same("Exec=\"/a%%b/FrameBridge\"", Exec("/a%b/FrameBridge"), "a percent sign");
    Same("Exec=\"/a\\\\$b/\\\\\"c/\\\\\\\\d\"", Exec("/a$b/\"c/\\d"), "a dollar, a quote and a backslash");
}

static void SystemLanguage()
{
    static string Tag(params string[] set) => Ui.LocaleTag(name => set.FirstOrDefault(one => one.StartsWith(name + "="))?.Split('=')[1]);
    Same("ru-RU", Tag("LANG=ru_RU.UTF-8"), "the usual form");
    Same("de", Tag("LANG=en_US.UTF-8", "LC_MESSAGES=de", "LC_ALL="), "messages before the rest, empty is unset");
    Same("sr-RS", Tag("LC_ALL=sr_RS@latin", "LANG=C"), "a variant");
    Same("", Tag(), "nothing set");
}

static void DisplayGone()
{
    static string? Socket(params string[] set) =>
        SessionEnd.DisplaySocket(name => set.FirstOrDefault(one => one.StartsWith(name + "="))?.Split('=')[1])?.Replace('\\', '/');
    Same("/run/user/1/wayland-1", Socket("WAYLAND_DISPLAY=wayland-1", "DISPLAY=:1", "XDG_RUNTIME_DIR=/run/user/1"), "wayland before x11");
    Same("/tmp/.X11-unix/X1", Socket("DISPLAY=:1.0"), "x11");
    Same(null, Socket("DISPLAY=laptop:10.0"), "another computer's screen");
    Same(null, Socket(), "no screen");

    var path = Path.Combine(Path.GetTempPath(), $"fb-{Environment.ProcessId}.sock");
    var display = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, 0);
    display.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(path));
    display.Listen();
    try
    {
        var gone = SessionEnd.UntilGoneAsync(path, TimeSpan.FromMilliseconds(20));
        display.Accept().Dispose(); // as X servers do to the silent
        using (display.Accept())
        {
            Same(false, gone.Wait(200), "gone while it holds the second connection");
            display.Dispose();
        }
        Same(true, gone.Wait(5000), "gone with the display");
    }
    finally
    {
        File.Delete(path);
    }
}

static void Terminals()
{
    Same("xdg-terminal-exec", Terminal.Choices(null).First()[0], "without a choice");
    Same("/opt/kitty -1", string.Join(' ', Terminal.Choices("/opt/kitty -1").First()), "a known one, chosen with an option");
    Same("mine -e", string.Join(' ', Terminal.Choices("mine").First()), "an unknown one");
    if (!OperatingSystem.IsLinux())
    {
        return;
    }
    var folder = Directory.CreateTempSubdirectory("fb-terminals").FullName;
    string[] Fake(string name, string body)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new[] { path, "-e" };
    }
    try
    {
        var words = Fake("words", "shift; exec \"$@\"");
        var text = Fake("text", "exec sh -c \"$2\"");
        var leaves = Fake("leaves", "shift; (sleep 0.5; \"$@\") & exit 0"); // a window of one that runs already
        var fails = Fake("fails", "exit 1");
        var ignores = Fake("ignores", "exit 0");
        var missing = new[] { folder + "/missing" };
        var output = folder + "/out";
        bool Run(params string[][] terminals)
        {
            File.Delete(output);
            return Terminal.RunAsync("sh", new[] { "-c", "printf '%s|' \"$@\" > \"$0\"", output, "it's", "a \"b\" $c", "" },
                                     () => false, terminals, startSeconds: 1).GetAwaiter().GetResult();
        }
        foreach (var terminal in new[] { words, text, leaves })
        {
            Same(true, Run(missing, fails, terminal), terminal[0]);
            Same("it's|a \"b\" $c||", File.ReadAllText(output), "the command's words from " + terminal[0]);
        }
        Same(true, Run(ignores, words), "after one that ran nothing");
        Same(false, Run(missing, fails), "with none that works");
        Same(0, Directory.GetFiles(Path.GetDirectoryName(Log.Path_)!, "terminal-*").Length, "scripts left behind");
    }
    finally
    {
        Directory.Delete(folder, true);
    }
}

// On the session bus there is, if any: CI makes one of its own. The icon
// shows in a real tray for a moment.
static void TrayOverBus()
{
    if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") is not { Length: > 0 })
    {
        Console.WriteLine("skipped, no session bus:");
        return;
    }
    var ui = new UiLoop();
    var clicks = 0;
    TrayState State(string status, bool enabled) => new(HeadsetIcon.Online, 64, new Rgb(255, 255, 255), "tip", new TrayItem[]
    {
        new(status, Enabled: false), new(""), new("snake_case", () => ++clicks, enabled, true, "Ctrl+Super+F"),
    });
    using var bus = SessionBus.Open() ?? throw new Exception("no bus");
    var tray = new Tray(bus, ui, State("one", true), () => { });
    bus.Start();
    tray.Register();
    string Ask(params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("busctl") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "--user", "--json=short", "--timeout=5", "--" }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }
        using var asked = System.Diagnostics.Process.Start(start)!;
        var answer = asked.StandardOutput.ReadToEnd().Trim();
        asked.WaitForExit();
        return asked.ExitCode == 0 ? answer : "error";
    }
    string Menu(params string[] arguments) =>
        Ask(new[] { "call", bus.Name, "/MenuBar", "com.canonical.dbusmenu" }.Concat(arguments).ToArray());
    void Holds(string part, string whole) => Same(true, whole.Contains(part), part + " in " + whole);

    var item = Ask("call", bus.Name, "/StatusNotifierItem", "org.freedesktop.DBus.Properties", "GetAll", "s", "org.kde.StatusNotifierItem");
    Holds("\"Menu\":{\"type\":\"o\",\"data\":\"/MenuBar\"}", item);
    Holds("[22,22,[", item);
    var layout = Menu("GetLayout", "iias", "0", "-1", "0");
    Holds("\"snake__case\"", layout);
    Holds("[[\"Control\",\"Super\",\"F\"]]", layout);
    Holds("\"separator\"", layout);
    Menu("Event", "isvu", "3", "clicked", "s", "", "0");
    Menu("EventGroup", "a(isvu)", "2", "3", "clicked", "s", "", "0", "1", "clicked", "s", "", "0");
    tray.Show(State("two", false));
    Menu("Event", "isvu", "3", "clicked", "s", "", "0"); // disabled by now
    Holds("\"two\"", Menu("GetGroupProperties", "aias", "1", "1", "0"));
    Same("error", Menu("GetProperty", "is", "99", "label"), "a line that isn't there");
    Same("error", Menu("NoSuchMethod"), "a method that isn't there");
    Holds("true", Ask("get-property", bus.Name, "/StatusNotifierItem", "org.kde.StatusNotifierItem", "ItemIsMenu"));
    ui.Stop();
    ui.Run();
    Same(2, clicks, "clicks on the enabled line");
}

static void ClipboardEcho()
{
    var clipboard = new FakeClipboard();
    var sent = new List<string>();
    var sync = new ClipboardSync(clipboard, sent.Add) { Mode = ClipboardMode.Both };
    Same(true, clipboard.Watching, "copies are wanted");
    clipboard.Copy("from the pc");
    sync.FromFrame("from the frame");
    Same("from the frame", clipboard.Text, "the pc's clipboard");
    Same("from the pc", string.Join("|", sent), "sent");
    sync.Mode = ClipboardMode.ToPc;
    clipboard.Copy("another");
    Same(1, sent.Count, "copies sent once only the pc takes them");
}

static void ClipboardPrivate()
{
    var clipboard = new FakeClipboard { Privacy = ClipboardPrivacy.Private };
    var sent = new List<string>();
    var sync = new ClipboardSync(clipboard, sent.Add) { Mode = ClipboardMode.Both };
    clipboard.Copy("from a password manager");
    sync.SendCurrent(true);
    Same(0, sent.Count, "private copies sent");
    clipboard.Privacy = ClipboardPrivacy.OptOut;
    clipboard.Copy("not for histories");
    Same(0, sent.Count, "sent without asking");
    sync.SendCurrent(true);
    Same(1, sent.Count, "sent when asked");
}

static void SoundFollows()
{
    const SoundRole main = SoundRole.Console, calls = SoundRole.Communications;
    // SteamVR started: the headset is the default, but for calls it always was.
    (FakeSound, HeadsetSound) Playing()
    {
        var outputs = new FakeSound { Now = { [main] = "speakers", [calls] = "headset" } };
        var sound = new HeadsetSound(outputs, new(), () => { });
        sound.Observe();
        outputs.Now[main] = "headset";
        return (outputs, sound);
    }

    var (pc, follow) = Playing();
    follow.HeadsetWentOff();
    Same("speakers", pc.Now[main], "off the head");
    Same("headset", pc.Now[calls], "a role without an output of the PC's");
    follow.HeadsetWentOn();
    Same("headset", pc.Now[main], "on the head");

    (pc, follow) = Playing();
    follow.HeadsetWentOff();
    pc.Now[main] = "monitor";
    follow.HeadsetWentOn();
    Same("monitor", pc.Now[main], "the user chose another");

    (pc, follow) = Playing();
    follow.HeadsetWentOff();
    pc.SteamVrRuns = false;
    follow.HeadsetWentOn();
    Same("speakers", pc.Now[main], "SteamVR ended meanwhile");

    (pc, follow) = Playing();
    follow.HeadsetWentOff();
    pc.Gone.Add("speakers");
    pc.Now[main] = "monitor";
    follow.HeadsetWentOn();
    Same("headset", pc.Now[main], "Windows chose, the speakers were unplugged");

    (pc, follow) = Playing();
    pc.Gone.Add("speakers");
    follow.HeadsetWentOff();
    Same("headset", pc.Now[main], "nowhere to go");

    pc = new FakeSound { Now = { [main] = "headset" } };
    var kept = new Dictionary<SoundRole, string>();
    var saves = 0;
    follow = new HeadsetSound(pc, kept, () => ++saves);
    follow.HeadsetWentOff();
    Same("headset", pc.Now[main], "started after SteamVR, never saw another output");

    pc.Now[main] = "speakers";
    follow.Observe();
    follow.Observe();
    Same(1, saves, "saved once");
    pc.Now[main] = "headset";
    follow = new HeadsetSound(pc, kept, () => ++saves);
    follow.HeadsetWentOff();
    Same("speakers", pc.Now[main], "started after SteamVR, known from the last run");

    (pc, follow) = Playing();
    follow.HeadsetWentOff();
    follow.Forget();
    follow.HeadsetWentOn();
    Same("speakers", pc.Now[main], "switched off meanwhile");
}

static void Batches()
{
    var batch = new FrameBatch();
    batch.Add(Protocol.PairFrame(Protocol.MouseMove, 3, -2));
    batch.Add(Protocol.PairFrame(Protocol.MouseMove, 4, -5));
    batch.Add(Protocol.KeyFrame(30, true));
    batch.Add(Protocol.PairFrame(Protocol.MouseMove, 1, 1));
    var expected = Protocol.PairFrame(Protocol.MouseMove, 7, -7)
        .Concat(Protocol.KeyFrame(30, true))
        .Concat(Protocol.PairFrame(Protocol.MouseMove, 1, 1));
    Same(Convert.ToHexString(expected.ToArray()), Convert.ToHexString(batch.Bytes), "the bytes");
}

// A router with a keyboard to press.
sealed class Keys
{
    public const int Ctrl = 0xA2, Shift = 0xA0, Alt = 0xA4, Win = 0x5B, Space = 0x20, PrintScreen = 0x2C, A = 0x41, F12 = 0x7B;

    static readonly Dictionary<int, ushort> Evdev = new()
    {
        [Ctrl] = 29, [Shift] = 42, [Alt] = 56, [Win] = 125, [Space] = 57, [PrintScreen] = 99, [A] = 30, [F12] = 88,
    };

    readonly List<string> sent_ = new();

    public KeyRouter Router { get; } = new(new AtOnce());
    public string Sent => string.Join(" ", sent_);

    public Keys() => Router.Key += (code, down) => sent_.Add((down ? "+" : "-") + code);

    public bool Down(int vk) => Router.Take(new KeyStroke(vk, vk, Evdev[vk], Up: false));
    public bool Up(int vk) => Router.Take(new KeyStroke(vk, vk, Evdev[vk], Up: true));

    // Stands for the UI thread.
    sealed class AtOnce : SynchronizationContext
    {
        public override void Post(SendOrPostCallback action, object? state) => action(state);
    }
}

sealed class FakeClipboard : IClipboard
{
    public event Action? Changed;
    public bool Watching { get; set; }
    public ClipboardPrivacy Privacy { get; set; }
    public string? Text { get; private set; }

    public void Copy(string text)
    {
        Text = text;
        Changed?.Invoke();
    }

    public bool SetText(string text)
    {
        Copy(text); // the system tells of our own change too
        return true;
    }

    public bool SetPicture(byte[] png) => true;
    public void Dispose() { }
}

sealed class FakeSound : ISoundOutputs
{
    public Dictionary<SoundRole, string> Now { get; } = new();
    public HashSet<string> Gone { get; } = new();
    public string? Default(SoundRole role) => Now.GetValueOrDefault(role);
    public bool SetDefault(SoundRole role, string id)
    {
        Now[role] = id;
        return true;
    }
    public bool Usable(string id) => !Gone.Contains(id);
    public bool IsHeadset(string id) => id == "headset";
    public bool SteamVrRuns { get; set; } = true;
}
