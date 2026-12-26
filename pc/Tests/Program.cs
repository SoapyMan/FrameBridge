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
    ("a copy goes to the frame, its own text doesn't come back", ClipboardEcho),
    ("private copies stay on the pc", ClipboardPrivate),
    ("a frame on the network can't name itself into ssh's arguments", NetworkNames),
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
