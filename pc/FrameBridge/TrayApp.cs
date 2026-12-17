using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace FrameBridge;

// The tray icon and its menu: the whole user interface. Grey: no Frame;
// blue: connected; orange: capturing (keys go to the Frame).
sealed class TrayApp : ApplicationContext
{
    readonly Settings settings_;
    readonly AgentLink link_;
    readonly KeyboardCapture capture_;
    readonly MouseCapture mouse_;
    readonly ToolStripMenuItem mouseItem_ = new("Захватывать и мышь");
    readonly ClipboardSync clipboard_;
    readonly NotifyIcon tray_;
    readonly SynchronizationContext ui_;
    readonly Icon offline_ = MakeIcon(Color.FromArgb(128, 128, 128));
    readonly Icon online_ = MakeIcon(Color.FromArgb(40, 120, 220));
    readonly Icon capturing_ = MakeIcon(Color.FromArgb(240, 130, 20));
    readonly ToolStripMenuItem statusItem_ = new() { Enabled = false };
    readonly ToolStripMenuItem captureItem_ = new();
    readonly ToolStripMenuItem autostartItem_ = new("Запускать вместе с Windows");
    readonly Dictionary<ClipboardMode, ToolStripMenuItem> clipboardItems_ = new();
    readonly Dictionary<IndicatorMode, ToolStripMenuItem> indicatorItems_ = new();
    readonly Dictionary<AutoCaptureMode, ToolStripMenuItem> autoItems_ = new();
    readonly Dictionary<string, ToolStripMenuItem> languageItems_ = new();
    readonly ToolStripMenuItem syncLayoutItem_ = new("Как раскладка Windows");
    PanelState panel_ = PanelState.None;
    // Capture the panel turned on, which its closing turns off again. A
    // capture the user started or ended by hand is theirs.
    bool autoCaptured_;
    readonly CaptureIndicator indicator_ = new();
    ulong clipboardSeq_;
    string agentStatus_ = "";

    public TrayApp()
    {
        ui_ = SynchronizationContext.Current as WindowsFormsSynchronizationContext
              ?? throw new InvalidOperationException("TrayApp needs the UI thread's context");
        settings_ = Settings.Load();
        link_ = new AgentLink(() => settings_);
        capture_ = new KeyboardCapture(ParseHotkey()) { IncludeMedia = !settings_.KeepMediaKeysOnPc };
        clipboard_ = new ClipboardSync(text => link_.Send(Protocol.ClipboardFrame(++clipboardSeq_, text)))
        {
            Mode = settings_.Clipboard,
        };

        capture_.Key += (code, down) => link_.Send(Protocol.KeyFrame(code, down));
        mouse_ = new MouseCapture { Sensitivity = settings_.MouseSensitivity };
        mouse_.Moved += (dx, dy) => link_.Send(Protocol.PairFrame(Protocol.MouseMove, dx, dy));
        mouse_.Wheel += (v, h) => link_.Send(Protocol.PairFrame(Protocol.MouseWheel, v, h));
        mouse_.Button += (button, down) => link_.Send(Protocol.ButtonFrame(button, down));
        capture_.HotkeyPressed += () => SetCapture(!capture_.Capturing);
        capture_.SetLanguageHotkey(settings_.LanguageHotkey);
        capture_.LanguageSwitched += NextLayout;
        link_.PanelReceived += panel => ui_.Post(_ => OnPanel(panel), null);
        link_.HeadsetReceived += worn => ui_.Post(_ => OnHeadset(worn), null);
        link_.StateChanged += state => ui_.Post(_ => OnLinkState(state), null);
        link_.StatusReceived += text => ui_.Post(_ => { agentStatus_ = text; UpdateUi(); }, null);
        link_.ClipboardReceived += text => ui_.Post(_ => clipboard_.FromFrame(text), null);
        SystemEvents.SessionSwitch += (_, _) => ui_.Post(_ => SetCapture(false), null);

        indicator_.Position = settings_.IndicatorPosition;
        tray_ = new NotifyIcon { Icon = offline_, Visible = true, ContextMenuStrip = BuildMenu() };
        tray_.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                SetCapture(!capture_.Capturing);
            }
        };
        UpdateUi();
        link_.Start();
    }

    Hotkey ParseHotkey()
    {
        try
        {
            return Hotkey.Parse(settings_.CaptureHotkey);
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            Log.Write("bad CaptureHotkey, using Ctrl+Alt+F12: " + error.Message);
            return Hotkey.Parse("Ctrl+Alt+F12");
        }
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(statusItem_);
        menu.Items.Add(new ToolStripSeparator());
        captureItem_.Click += (_, _) => SetCapture(!capture_.Capturing);
        menu.Items.Add(captureItem_);

        var clipboard = new ToolStripMenuItem("Буфер обмена");
        foreach (var (mode, label) in new[]
                 {
                     (ClipboardMode.Off, "Не синхронизировать"),
                     (ClipboardMode.ToFrame, "Только ПК → Frame"),
                     (ClipboardMode.ToPc, "Только Frame → ПК"),
                     (ClipboardMode.Both, "В обе стороны"),
                 })
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) => SetClipboardMode(mode);
            clipboardItems_[mode] = item;
            clipboard.DropDownItems.Add(item);
        }
        clipboard.DropDownItems.Add(new ToolStripSeparator());
        clipboard.DropDownItems.Add("Отправить буфер ПК на Frame сейчас", null, (_, _) =>
        {
            if (link_.State == LinkState.Connected && settings_.Clipboard is ClipboardMode.ToFrame or ClipboardMode.Both)
            {
                clipboard_.SendCurrent(true);
            }
        });
        mouseItem_.Click += (_, _) => SetMouseCapture(!settings_.CaptureMouse);
        menu.Items.Add(mouseItem_);
        menu.Items.Add(clipboard);

        var indicator = new ToolStripMenuItem("Показывать захват");
        foreach (var (mode, label) in new[]
                 {
                     (IndicatorMode.Overlay, "Окном на экране"),
                     (IndicatorMode.Notification, "Уведомлением Windows"),
                     (IndicatorMode.Off, "Только значком в трее"),
                 })
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) => SetIndicatorMode(mode);
            indicatorItems_[mode] = item;
            indicator.DropDownItems.Add(item);
        }
        menu.Items.Add(indicator);

        var auto = new ToolStripMenuItem("Захват при открытии клавиатуры Frame");
        foreach (var (mode, label) in new[]
                 {
                     (AutoCaptureMode.ExceptStream, "Да, кроме стрима"),
                     (AutoCaptureMode.Always, "Всегда"),
                     (AutoCaptureMode.Off, "Нет, только хоткеем"),
                 })
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) => { settings_.AutoCapture = mode; settings_.Save(); UpdateUi(); };
            autoItems_[mode] = item;
            auto.DropDownItems.Add(item);
        }
        menu.Items.Add(auto);

        var language = new ToolStripMenuItem("Язык во Frame");
        syncLayoutItem_.Click += (_, _) =>
        {
            settings_.SyncLayout = !settings_.SyncLayout;
            settings_.Save();
            if (capture_.Capturing)
            {
                SendLayout();
                if (!settings_.SyncLayout)
                {
                    link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", "") }));
                }
            }
            UpdateUi();
        };
        language.DropDownItems.Add(syncLayoutItem_);
        language.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (value, label) in new[]
                 {
                     ("alt+shift", "Переключать Alt+Shift"), ("ctrl+shift", "Переключать Ctrl+Shift"),
                     ("win+space", "Переключать Win+Space"), ("ctrl+space", "Переключать Ctrl+Space"),
                     ("none", "Не переключать при захвате"),
                 })
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) =>
            {
                settings_.LanguageHotkey = value;
                settings_.Save();
                capture_.SetLanguageHotkey(value);
                UpdateUi();
            };
            languageItems_[value] = item;
            language.DropDownItems.Add(item);
        }
        menu.Items.Add(language);

        autostartItem_.Click += (_, _) => Autostart.Set(!Autostart.Enabled);
        menu.Items.Add(autostartItem_);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Переподключиться", null, (_, _) => link_.Reconnect());
        menu.Items.Add("Открыть настройки…", null, (_, _) => Open(Settings.FilePath));
        menu.Items.Add("Открыть журнал…", null, (_, _) => Open(Log.Path_));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => UpdateUi();
        return menu;
    }

    static void Open(string path)
    {
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = false });
        }
    }

    void SetClipboardMode(ClipboardMode mode)
    {
        settings_.Clipboard = mode;
        settings_.Save();
        clipboard_.Mode = mode;
        link_.Send(Protocol.SettingsFrame(new[]
        {
            new KeyValuePair<string, string>("clipboard", Settings.ModeName(mode)),
        }));
        UpdateUi();
    }


    // The Frame keyboard opened or closed: take the PC's keyboard while it
    // is open, unless the user said otherwise.
    void OnPanel(PanelState panel)
    {
        var opened = panel.Shown && !panel_.Shown;
        var closed = !panel.Shown && panel_.Shown;
        panel_ = panel;
        if (opened && !capture_.Capturing && !headsetOff_ && settings_.AutoCapture != AutoCaptureMode.Off &&
            !(panel.Stream && settings_.AutoCapture == AutoCaptureMode.ExceptStream))
        {
            SetCapture(true, automatic: true);
        }
        else if (closed && autoCaptured_ && capture_.Capturing)
        {
            SetCapture(false, automatic: true);
        }
        UpdateUi();
    }

    bool headsetOff_; // the Frame says its headset is off

    // Nobody types into a headset lying on the desk: its keyboard and mouse
    // come back to the PC, and a keyboard opening there doesn't take them.
    void OnHeadset(bool worn)
    {
        headsetOff_ = !worn;
        Log.Write(worn ? "headset on" : "headset off");
        if (!worn && capture_.Capturing)
        {
            SetCapture(false);
            if (settings_.CaptureIndicator == IndicatorMode.Overlay)
            {
                indicator_.ShowMessage("Шлем снят", "Клавиатура и мышь снова на ПК", 2000);
            }
        }
        UpdateUi();
    }

    void SetMouseCapture(bool on)
    {
        settings_.CaptureMouse = on;
        settings_.Save();
        if (capture_.Capturing)
        {
            mouse_.SetCapturing(on);
            link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
            Indicate(true);
        }
        UpdateUi();
    }

    void SetIndicatorMode(IndicatorMode mode)
    {
        settings_.CaptureIndicator = mode;
        settings_.Save();
        indicator_.Clear();
        if (capture_.Capturing)
        {
            Indicate(true);
        }
        UpdateUi();
    }

    // `lost`: capture ended because the Frame went away, not by request.
    void Indicate(bool capturing, bool lost = false)
    {
        var hotkey = settings_.CaptureHotkey;
        switch (settings_.CaptureIndicator)
        {
        case IndicatorMode.Overlay when capturing:
            indicator_.ShowCapturing(hotkey, mouse_.Capturing, LayoutName());
            break;
        case IndicatorMode.Overlay when lost:
            indicator_.ShowMessage("Связь с Frame потеряна", "Клавиатура снова работает на ПК", 3000, true);
            break;
        case IndicatorMode.Overlay:
            indicator_.ShowMessage("Клавиатура снова на ПК", "Печатать во Frame: " + hotkey, 1500);
            break;
        case IndicatorMode.Notification:
            tray_.ShowBalloonTip(capturing ? 3000 : 1500, "FrameBridge",
                capturing ? (mouse_.Capturing ? "Клавиатура и мышь управляют Frame. Вернуть ПК: "
                                                    : "Клавиатура печатает во Frame. Вернуть ПК: ") + hotkey
                : lost ? "Связь с Frame потеряна, клавиатура снова на ПК"
                       : "Клавиатура снова на ПК",
                lost ? ToolTipIcon.Warning : ToolTipIcon.Info);
            break;
        }
    }

    IntPtr layout_; // the Windows layout the Frame types in while capturing

    string LayoutName() => settings_.SyncLayout && layout_ != IntPtr.Zero ? Layouts.ShortName(layout_) : "";

    void SendLayout()
    {
        if (!settings_.SyncLayout || layout_ == IntPtr.Zero)
        {
            return;
        }
        var name = Layouts.ToXkb(layout_);
        Log.Write("layout " + name);
        link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", name) }));
    }

    void NextLayout()
    {
        if (!capture_.Capturing || !settings_.SyncLayout)
        {
            return;
        }
        var installed = Layouts.Installed();
        if (installed.Length == 0)
        {
            return;
        }
        var at = Array.IndexOf(installed, layout_);
        layout_ = installed[(at + 1) % installed.Length];
        SendLayout();
        if (settings_.CaptureIndicator == IndicatorMode.Overlay)
        {
            indicator_.ShowCapturing(settings_.CaptureHotkey, mouse_.Capturing, LayoutName());
        }
        UpdateUi();
    }

    // `automatic`: the Frame keyboard's panel asked; such a capture takes
    // only the keyboard, as the panel can't use the mouse.
    void SetCapture(bool on, bool automatic = false)
    {
        if (on && link_.State != LinkState.Connected)
        {
            tray_.ShowBalloonTip(2000, "FrameBridge", "Нет связи с Frame — захват не включён.", ToolTipIcon.Warning);
            return;
        }
        if (on == capture_.Capturing)
        {
            return;
        }
        autoCaptured_ = on && automatic;
        if (on)
        {
            // The Frame starts in the language the PC is typing now.
            layout_ = Layouts.Foreground();
            SendLayout();
        }
        else if (layout_ != IntPtr.Zero)
        {
            if (settings_.SyncLayout)
            {
                Layouts.Activate(layout_); // and the PC goes on in the Frame's last one
            }
            // The Frame's own layout again: Full Keyboard's laser typing
            // goes through it too.
            link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", "") }));
            layout_ = IntPtr.Zero;
        }
        capture_.SetCapturing(on);
        mouse_.SetCapturing(on && settings_.CaptureMouse && !automatic);
        link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
        Log.Write(on ? "capture on" : "capture off");
        Indicate(on);
        UpdateUi();
    }

    void OnLinkState(LinkState state)
    {
        if (state != LinkState.Connected)
        {
            if (capture_.Capturing)
            {
                Indicate(false, lost: true);
            }
            capture_.SetCapturing(false); // never swallow keys that go nowhere
            mouse_.SetCapturing(false);
            autoCaptured_ = false;
            panel_ = PanelState.None;
            headsetOff_ = false;
            agentStatus_ = "";
        }
        UpdateUi();
    }

    void UpdateUi()
    {
        var connected = link_.State == LinkState.Connected;
        var hotkey = settings_.CaptureHotkey;
        tray_.Icon = capture_.Capturing ? capturing_ : connected ? online_ : offline_;
        var state = link_.State switch
        {
            LinkState.Connected => "Frame подключён",
            LinkState.Connecting => "Подключение к Frame…",
            _ => "Frame не найден, повтор…",
        };
        if (connected && headsetOff_)
        {
            state += ", шлем снят";
        }
        if (connected && panel_.Shown)
        {
            state += ", клавиатура Frame открыта";
        }
        if (capture_.Capturing && LayoutName().Length > 0)
        {
            state += ", язык " + LayoutName();
        }
        statusItem_.Text = agentStatus_.Length > 0 ? state + " (" + agentStatus_ + ")" : state;
        captureItem_.Text = (capture_.Capturing ? "Вернуть клавиатуру ПК" : "Печатать во Frame") + "\t" + hotkey;
        captureItem_.Checked = capture_.Capturing;
        captureItem_.Enabled = connected || capture_.Capturing;
        foreach (var (mode, item) in clipboardItems_)
        {
            item.Checked = settings_.Clipboard == mode;
        }
        foreach (var (mode, item) in indicatorItems_)
        {
            item.Checked = settings_.CaptureIndicator == mode;
        }
        mouseItem_.Checked = settings_.CaptureMouse;
        foreach (var (mode, item) in autoItems_)
        {
            item.Checked = settings_.AutoCapture == mode;
        }
        syncLayoutItem_.Checked = settings_.SyncLayout;
        foreach (var (value, item) in languageItems_)
        {
            item.Checked = settings_.LanguageHotkey == value;
            item.Enabled = settings_.SyncLayout;
        }
        autostartItem_.Checked = Autostart.Enabled;
        var tip = capture_.Capturing ? "FrameBridge: клавиатура печатает во Frame" : "FrameBridge: " + state;
        tray_.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    static Icon MakeIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var body = new SolidBrush(color);
            using var path = new GraphicsPath();
            path.AddArc(1, 7, 8, 8, 180, 90);
            path.AddArc(23, 7, 8, 8, 270, 90);
            path.AddArc(23, 19, 8, 8, 0, 90);
            path.AddArc(1, 19, 8, 8, 90, 90);
            path.CloseFigure();
            g.FillPath(body, path);
            using var key = new SolidBrush(Color.White);
            for (var row = 0; row < 2; ++row)
            {
                for (var column = 0; column < 5; ++column)
                {
                    g.FillRectangle(key, 4 + column * 5, 10 + row * 5, 3, 3);
                }
            }
            g.FillRectangle(key, 8, 21, 16, 3);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        capture_.SetCapturing(false);
        mouse_.SetCapturing(false);
        link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
        tray_.Visible = false;
        mouse_.Dispose();
        indicator_.Dispose();
        capture_.Dispose();
        clipboard_.Dispose();
        link_.Dispose();
        tray_.Dispose();
        base.ExitThreadCore();
    }
}

// HKCU\...\Run: starts the helper at sign-in, no administrator rights needed.
static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "FrameBridge";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(Name) is string;
        }
    }

    // FK Remote's entry starts an executable that no longer exists here:
    // it becomes FrameBridge's own.
    public static void MigrateFromFkRemote()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (key.GetValue("FkRemote") is not string)
        {
            return;
        }
        key.DeleteValue("FkRemote", false);
        key.SetValue(Name, "\"" + Environment.ProcessPath + "\"");
        Log.Write("autostart carried over from FK Remote");
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (on)
        {
            key.SetValue(Name, "\"" + Environment.ProcessPath + "\"");
        }
        else
        {
            key.DeleteValue(Name, false);
        }
    }
}
