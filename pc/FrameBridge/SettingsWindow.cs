using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FrameBridge;

// What the settings window changes, and how: the tray app applies each change
// at once (capture, the link, the banner) and saves settings.json.
interface ISettingsActions
{
    Settings Settings { get; }
    string FrameDescription { get; }
    void SetCaptureHotkey(string hotkey);
    void SetAutoCapture(AutoCaptureMode mode);
    void SetHeadsetCapture(HeadsetCaptureMode mode);
    void SetScreenshot(ScreenshotMode mode);
    void SetScreenshotCamera(bool on);
    void SetSyncLayout(bool on);
    void SetLanguageHotkey(string value);
    void SetKeepMediaKeys(bool on);
    void SetMouseCapture(bool on);
    void SetMouseInVr(bool on);
    void SetMouseVrHotkey(string hotkey);
    void SetSensitivity(double value);
    void SetClipboardMode(ClipboardMode mode);
    void SendClipboardNow();
    void SetIndicatorMode(IndicatorMode mode);
    void SetIndicatorPosition(IndicatorPosition position);
    void SetVrBanner(bool on);
    void SetBatteryNotify(bool on);
    void SetBatteryLowPercent(int percent);
    void SetAwakeReminder(bool on);
    void SetAutoSleep(bool on);
    void SetAutoSleepMinutes(int minutes);
    void SetUiLanguage(string tag);
    void SetAutostart(bool on);
    void OpenSetup();
    // While a hotkey field has focus, pressing the current hotkey records it
    // instead of toggling capture.
    void PauseHotkeys(bool paused);
}

// Every setting in one window, applied as it changes; the tray menu keeps only
// what is toggled while working.
sealed class SettingsWindow : Form
{
    readonly ISettingsActions actions_;
    readonly TableLayoutPanel body_ = new()
    {
        Dock = DockStyle.Fill,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 2,
        Padding = new Padding(12),
    };
    bool loading_; // values are being shown, not chosen
    Label frame_ = new();
    HotkeyBox captureHotkey_ = new(false);
    ComboBox auto_ = Choice();
    ComboBox headset_ = Choice();
    ComboBox screenshot_ = Choice();
    CheckBox screenshotCamera_ = new();
    CheckBox syncLayout_ = new();
    ComboBox languageHotkey_ = Choice();
    CheckBox media_ = new();
    CheckBox mouse_ = new();
    CheckBox mouseVr_ = new();
    HotkeyBox mouseVrHotkey_ = new(true);
    NumericUpDown sensitivity_ = new();
    ComboBox clipboard_ = Choice();
    ComboBox indicator_ = Choice();
    ComboBox position_ = Choice();
    CheckBox vrBanner_ = new();
    CheckBox batteryNotify_ = new();
    TrackBar batteryLow_ = new();
    Label batteryLowText_ = new();
    CheckBox awakeReminder_ = new();
    CheckBox autoSleep_ = new();
    TrackBar sleepMinutes_ = new();
    Label sleepMinutesText_ = new();
    ComboBox uiLanguage_ = Choice();
    CheckBox autostart_ = new();

    static readonly (AutoCaptureMode Mode, string Key)[] AutoModes =
    {
        (AutoCaptureMode.ExceptStream, "menu.auto.except_stream"),
        (AutoCaptureMode.Always, "menu.auto.always"),
        (AutoCaptureMode.Off, "menu.auto.off"),
    };
    static readonly (HeadsetCaptureMode Mode, string Key)[] HeadsetModes =
    {
        (HeadsetCaptureMode.Off, "settings.headset.off"),
        (HeadsetCaptureMode.ControllersOff, "settings.headset.controllers_off"),
        (HeadsetCaptureMode.Always, "settings.headset.always"),
    };
    static readonly (ScreenshotMode Mode, string Key)[] ScreenshotModes =
    {
        (ScreenshotMode.Clipboard, "settings.screenshot.clipboard"),
        (ScreenshotMode.File, "settings.screenshot.file"),
        (ScreenshotMode.Both, "settings.screenshot.both"),
        (ScreenshotMode.Off, "settings.screenshot.off"),
    };
    // The slider's steps, in percent: 10 to 50.
    const int BatteryStep = 5;
    const int SleepStep = 5; // minutes
    static readonly string[] LanguageHotkeys = { "alt+shift", "ctrl+shift", "win+space", "ctrl+space", "none" };
    static readonly (ClipboardMode Mode, string Key)[] ClipboardModes =
    {
        (ClipboardMode.Both, "menu.clipboard.both"),
        (ClipboardMode.ToFrame, "menu.clipboard.to_frame"),
        (ClipboardMode.ToPc, "menu.clipboard.to_pc"),
        (ClipboardMode.Off, "menu.clipboard.off"),
    };
    static readonly (IndicatorMode Mode, string Key)[] IndicatorModes =
    {
        (IndicatorMode.Overlay, "menu.indicator.overlay"),
        (IndicatorMode.Notification, "menu.indicator.notification"),
        (IndicatorMode.Off, "menu.indicator.off"),
    };
    static readonly (IndicatorPosition Position, string Key)[] Positions =
    {
        (IndicatorPosition.TopCenter, "settings.position.top_center"),
        (IndicatorPosition.BottomCenter, "settings.position.bottom_center"),
        (IndicatorPosition.TopRight, "settings.position.top_right"),
        (IndicatorPosition.BottomRight, "settings.position.bottom_right"),
    };
    List<string> uiTags_ = new();

    public SettingsWindow(ISettingsActions actions)
    {
        actions_ = actions;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Controls.Add(body_);
        Build();
    }

    static ComboBox Choice() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };

    // Built again in another interface language: every control is new.
    public void Build()
    {
        SuspendLayout();
        body_.Controls.Clear();
        Text = Ui.T("settings.title");
        frame_ = new Label { AutoSize = true, Margin = new Padding(3, 8, 12, 3) };
        captureHotkey_ = new HotkeyBox(false);
        auto_ = Choice();
        headset_ = Choice();
        screenshot_ = Choice();
        screenshotCamera_ = new CheckBox { AutoSize = true, Text = Ui.T("settings.screenshot.camera") };
        syncLayout_ = new CheckBox { AutoSize = true, Text = Ui.T("settings.sync_layout") };
        languageHotkey_ = Choice();
        media_ = new CheckBox { AutoSize = true, Text = Ui.T("settings.media_keys") };
        mouse_ = new CheckBox { AutoSize = true, Text = Ui.T("menu.mouse") };
        mouseVr_ = new CheckBox { AutoSize = true, Text = Ui.T("menu.mouse_vr") };
        mouseVrHotkey_ = new HotkeyBox(true);
        sensitivity_ = new NumericUpDown { Minimum = 0.1m, Maximum = 5m, Increment = 0.1m, DecimalPlaces = 2, Width = 80 };
        clipboard_ = Choice();
        indicator_ = Choice();
        position_ = Choice();
        vrBanner_ = new CheckBox { AutoSize = true, Text = Ui.T("settings.vr_banner") };
        batteryNotify_ = new CheckBox { AutoSize = true, Text = Ui.T("settings.battery.notify") };
        batteryLow_ = new TrackBar { Minimum = 10 / BatteryStep, Maximum = 50 / BatteryStep, LargeChange = 1, AutoSize = false, Width = 200, Height = 32 };
        batteryLowText_ = new Label { AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
        awakeReminder_ = new CheckBox { AutoSize = true };
        autoSleep_ = new CheckBox { AutoSize = true, Text = Ui.T("settings.battery.sleep") };
        sleepMinutes_ = new TrackBar { Minimum = 5 / SleepStep, Maximum = 60 / SleepStep, LargeChange = 1, AutoSize = false, Width = 200, Height = 32 };
        sleepMinutesText_ = new Label { AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
        uiLanguage_ = Choice();
        autostart_ = new CheckBox { AutoSize = true, Text = Ui.T("menu.autostart") };

        // Two columns: in one the window is taller than a laptop's screen.
        var left = Column();
        var right = Column();
        right.Margin = new Padding(12, 0, 0, 0);
        body_.Controls.Add(left, 0, 0);
        body_.Controls.Add(right, 1, 0);

        var setup = new Button { AutoSize = true, Text = Ui.T("menu.setup") };
        setup.Click += (_, _) => actions_.OpenSetup();
        left.Controls.Add(Group("settings.group.frame", Row(frame_, setup)));

        foreach (var (_, key) in AutoModes)
        {
            auto_.Items.Add(Ui.T(key));
        }
        foreach (var (_, key) in HeadsetModes)
        {
            headset_.Items.Add(Ui.T(key));
        }
        foreach (var (_, key) in ScreenshotModes)
        {
            screenshot_.Items.Add(Ui.T(key));
        }
        foreach (var value in LanguageHotkeys)
        {
            languageHotkey_.Items.Add(value == "none" ? Ui.T("menu.layout.none") : Ui.T("menu.layout.hotkey", HotkeyName(value)));
        }
        left.Controls.Add(Group("settings.group.keyboard",
            Labeled("settings.capture_hotkey", captureHotkey_),
            Labeled("menu.auto", auto_),
            Labeled("settings.headset", headset_),
            syncLayout_,
            Labeled("settings.language_hotkey", languageHotkey_),
            media_));

        left.Controls.Add(Group("settings.group.screenshot",
            Labeled("settings.screenshot", screenshot_),
            screenshotCamera_));

        left.Controls.Add(Group("settings.group.mouse",
            mouse_,
            Row(mouseVr_, mouseVrHotkey_),
            Labeled("settings.sensitivity", sensitivity_)));

        foreach (var (_, key) in ClipboardModes)
        {
            clipboard_.Items.Add(Ui.T(key));
        }
        var send = new Button { AutoSize = true, Text = Ui.T("menu.clipboard.send_now") };
        send.Click += (_, _) => actions_.SendClipboardNow();
        right.Controls.Add(Group("menu.clipboard", Row(clipboard_, send)));

        foreach (var (_, key) in IndicatorModes)
        {
            indicator_.Items.Add(Ui.T(key));
        }
        foreach (var (_, key) in Positions)
        {
            position_.Items.Add(Ui.T(key));
        }
        right.Controls.Add(Group("menu.indicator", Row(indicator_, position_), vrBanner_));

        right.Controls.Add(Group("settings.group.battery",
            batteryNotify_,
            Labeled("settings.battery.low", Row(batteryLow_, batteryLowText_)),
            autoSleep_,
            Labeled("settings.battery.sleep_after", Row(sleepMinutes_, sleepMinutesText_)),
            awakeReminder_));

        var system = Ui.Available.FirstOrDefault(language => language.Tag == Ui.SystemTag).Name ?? "English";
        uiTags_ = new List<string> { "" };
        uiLanguage_.Items.Add(Ui.T("menu.ui_language.system", system));
        foreach (var (tag, name) in Ui.Available)
        {
            uiTags_.Add(tag);
            uiLanguage_.Items.Add(name);
        }
        var file = new Button { AutoSize = true, Text = Ui.T("settings.open_file") };
        file.Click += (_, _) => Open(Settings.FilePath);
        var log = new Button { AutoSize = true, Text = Ui.T("menu.log") };
        log.Click += (_, _) => Open(Log.Path_);
        right.Controls.Add(Group("settings.group.general",
            Labeled("menu.ui_language", uiLanguage_),
            autostart_,
            Row(file, log)));

        var close = new Button { AutoSize = true, Text = Ui.T("setup.close"), Anchor = AnchorStyles.Right };
        close.Click += (_, _) => Close();
        CancelButton = close;
        body_.Controls.Add(close, 1, 1);

        ShowValues();
        Wire();
        ResumeLayout(true);
    }

    // The settings as they are now, also after a hotkey or the tray changed one.
    public void ShowValues()
    {
        var settings = actions_.Settings;
        loading_ = true;
        try
        {
            frame_.Text = actions_.FrameDescription;
            captureHotkey_.Hotkey = settings.CaptureHotkey;
            auto_.SelectedIndex = Array.FindIndex(AutoModes, item => item.Mode == settings.AutoCapture);
            headset_.SelectedIndex = Array.FindIndex(HeadsetModes, item => item.Mode == settings.HeadsetCapture);
            screenshot_.SelectedIndex = Array.FindIndex(ScreenshotModes, item => item.Mode == settings.Screenshot);
            screenshotCamera_.Checked = settings.ScreenshotCamera;
            screenshotCamera_.Enabled = settings.Screenshot != ScreenshotMode.Off;
            syncLayout_.Checked = settings.SyncLayout;
            languageHotkey_.SelectedIndex = Math.Max(0, Array.IndexOf(LanguageHotkeys, settings.LanguageHotkey));
            languageHotkey_.Enabled = settings.SyncLayout;
            media_.Checked = settings.KeepMediaKeysOnPc;
            mouse_.Checked = settings.CaptureMouse;
            mouseVr_.Checked = settings.MouseInVr;
            mouseVrHotkey_.Hotkey = settings.MouseVrHotkey;
            sensitivity_.Value = Math.Clamp((decimal)settings.MouseSensitivity, sensitivity_.Minimum, sensitivity_.Maximum);
            clipboard_.SelectedIndex = Array.FindIndex(ClipboardModes, item => item.Mode == settings.Clipboard);
            indicator_.SelectedIndex = Array.FindIndex(IndicatorModes, item => item.Mode == settings.CaptureIndicator);
            position_.SelectedIndex = Array.FindIndex(Positions, item => item.Position == settings.IndicatorPosition);
            position_.Enabled = settings.CaptureIndicator == IndicatorMode.Overlay;
            vrBanner_.Checked = settings.VrBanner;
            batteryNotify_.Checked = settings.BatteryNotify;
            batteryLow_.Value = Math.Clamp(settings.BatteryLowPercent / BatteryStep, batteryLow_.Minimum, batteryLow_.Maximum);
            batteryLow_.Enabled = settings.BatteryNotify;
            batteryLowText_.Text = settings.BatteryLowPercent + "%";
            awakeReminder_.Text = Ui.T("settings.battery.awake", settings.AwakeAfterMinutes);
            awakeReminder_.Checked = settings.AwakeReminder;
            autoSleep_.Checked = settings.AutoSleep;
            sleepMinutes_.Value = Math.Clamp(settings.AutoSleepMinutes / SleepStep, sleepMinutes_.Minimum, sleepMinutes_.Maximum);
            sleepMinutes_.Enabled = settings.AutoSleep;
            sleepMinutesText_.Text = Ui.T("settings.battery.minutes", settings.AutoSleepMinutes);
            uiLanguage_.SelectedIndex = Math.Max(0, uiTags_.IndexOf(settings.UiLanguage));
            autostart_.Checked = Autostart.Enabled;
        }
        finally
        {
            loading_ = false;
        }
    }

    void Wire()
    {
        void When(Control control, Action apply)
        {
            EventHandler handler = (_, _) =>
            {
                if (!loading_)
                {
                    apply();
                }
            };
            switch (control)
            {
            case ComboBox box:
                box.SelectedIndexChanged += handler;
                break;
            case CheckBox box:
                box.CheckedChanged += handler;
                break;
            case NumericUpDown box:
                box.ValueChanged += handler;
                break;
            case TrackBar bar:
                bar.ValueChanged += handler;
                break;
            }
        }
        captureHotkey_.Changed += () => actions_.SetCaptureHotkey(captureHotkey_.Hotkey);
        captureHotkey_.Editing += actions_.PauseHotkeys;
        mouseVrHotkey_.Changed += () => actions_.SetMouseVrHotkey(mouseVrHotkey_.Hotkey);
        mouseVrHotkey_.Editing += actions_.PauseHotkeys;
        When(auto_, () => actions_.SetAutoCapture(AutoModes[auto_.SelectedIndex].Mode));
        When(headset_, () => actions_.SetHeadsetCapture(HeadsetModes[headset_.SelectedIndex].Mode));
        When(screenshot_, () =>
        {
            actions_.SetScreenshot(ScreenshotModes[screenshot_.SelectedIndex].Mode);
            screenshotCamera_.Enabled = actions_.Settings.Screenshot != ScreenshotMode.Off;
        });
        When(screenshotCamera_, () => actions_.SetScreenshotCamera(screenshotCamera_.Checked));
        When(syncLayout_, () => actions_.SetSyncLayout(syncLayout_.Checked));
        When(languageHotkey_, () => actions_.SetLanguageHotkey(LanguageHotkeys[languageHotkey_.SelectedIndex]));
        When(media_, () => actions_.SetKeepMediaKeys(media_.Checked));
        When(mouse_, () => actions_.SetMouseCapture(mouse_.Checked));
        When(mouseVr_, () => actions_.SetMouseInVr(mouseVr_.Checked));
        When(sensitivity_, () => actions_.SetSensitivity((double)sensitivity_.Value));
        When(clipboard_, () => actions_.SetClipboardMode(ClipboardModes[clipboard_.SelectedIndex].Mode));
        When(indicator_, () => actions_.SetIndicatorMode(IndicatorModes[indicator_.SelectedIndex].Mode));
        When(position_, () => actions_.SetIndicatorPosition(Positions[position_.SelectedIndex].Position));
        When(vrBanner_, () => actions_.SetVrBanner(vrBanner_.Checked));
        When(batteryNotify_, () => actions_.SetBatteryNotify(batteryNotify_.Checked));
        When(batteryLow_, () => actions_.SetBatteryLowPercent(batteryLow_.Value * BatteryStep));
        When(autoSleep_, () => actions_.SetAutoSleep(autoSleep_.Checked));
        When(sleepMinutes_, () => actions_.SetAutoSleepMinutes(sleepMinutes_.Value * SleepStep));
        When(awakeReminder_, () => actions_.SetAwakeReminder(awakeReminder_.Checked));
        When(uiLanguage_, () =>
        {
            var tag = uiTags_[uiLanguage_.SelectedIndex];
            // The window is rebuilt in the new language: after this handler.
            BeginInvoke(() => actions_.SetUiLanguage(tag));
        });
        When(autostart_, () => actions_.SetAutostart(autostart_.Checked));
    }

    static string HotkeyName(string value) =>
        string.Join("+", value.Split('+').Select(part => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(part)));

    static GroupBox Group(string key, params Control[] rows)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
        };
        foreach (var row in rows)
        {
            table.Controls.Add(row);
        }
        var group = new GroupBox
        {
            Text = Ui.T(key),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 4, 8, 6),
            Margin = new Padding(0, 0, 0, 8),
        };
        group.Controls.Add(table);
        return group;
    }

    static TableLayoutPanel Column() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        Margin = Padding.Empty,
    };

    static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        row.Controls.AddRange(controls);
        return row;
    }

    static FlowLayoutPanel Labeled(string key, Control control) =>
        Row(new Label { AutoSize = true, Text = Ui.T(key), Margin = new Padding(3, 7, 6, 3) }, control);

    static void Open(string path)
    {
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = false });
        }
    }
}

// A field that records a key combination as it is pressed: "Ctrl+Alt+F12".
// Esc leaves it as it was; Backspace or Delete empties it where that is allowed.
sealed class HotkeyBox : TextBox
{
    readonly bool optional_;
    string hotkey_ = "";

    public event Action? Changed;
    public event Action<bool>? Editing;

    public HotkeyBox(bool optional)
    {
        optional_ = optional;
        ReadOnly = true;
        ShortcutsEnabled = false;
        Width = 160;
        BackColor = SystemColors.Window;
        Cursor = Cursors.Hand;
    }

    public string Hotkey
    {
        get => hotkey_;
        set
        {
            hotkey_ = value;
            Text = value.Length > 0 ? value : Ui.T("settings.hotkey.none");
        }
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Editing?.Invoke(true);
        Text = Ui.T("settings.hotkey.press");
    }

    protected override void OnLeave(EventArgs e)
    {
        Hotkey = hotkey_;
        Editing?.Invoke(false);
        base.OnLeave(e);
    }

    [DllImport("user32.dll")]
    static extern short GetKeyState(int key);

    static bool WinHeld() => GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0;

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        // Tab, arrows and Alt combinations arrive here first: all are keys
        // to record while the field has focus, except a plain Tab.
        var key = keys & Keys.KeyCode;
        if (key == Keys.Tab && (keys & Keys.Modifiers) == 0)
        {
            return base.ProcessCmdKey(ref message, keys);
        }
        Record(key, keys & Keys.Modifiers);
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = e.SuppressKeyPress = true;
        Record(e.KeyCode, e.Modifiers);
    }

    void Record(Keys key, Keys modifiers)
    {
        if (key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.None)
        {
            return; // a modifier alone: the combination isn't finished
        }
        var win = WinHeld();
        if (modifiers == Keys.None && !win)
        {
            if (key == Keys.Escape)
            {
                Parent?.SelectNextControl(this, true, true, true, true);
                return;
            }
            if (optional_ && key is Keys.Back or Keys.Delete)
            {
                Commit("");
            }
            return; // a key alone would take it from every application
        }
        var parts = new List<string>();
        if ((modifiers & Keys.Control) != 0)
        {
            parts.Add("Ctrl");
        }
        if ((modifiers & Keys.Alt) != 0)
        {
            parts.Add("Alt");
        }
        if ((modifiers & Keys.Shift) != 0)
        {
            parts.Add("Shift");
        }
        if (win)
        {
            parts.Add("Win");
        }
        parts.Add(key.ToString());
        Commit(string.Join("+", parts));
    }

    void Commit(string hotkey)
    {
        Hotkey = hotkey;
        Changed?.Invoke();
        Parent?.SelectNextControl(this, true, true, true, true);
    }
}

// For --settings-preview: the window over default settings, changing nothing.
sealed class PreviewSettingsActions : ISettingsActions
{
    public Settings Settings { get; } = new() { Host = "192.168.1.20", FrameName = "frame" };
    public string FrameDescription => $"{Settings.FrameName} ({Settings.Host})";
    public void SetCaptureHotkey(string hotkey) { }
    public void SetAutoCapture(AutoCaptureMode mode) { }
    public void SetHeadsetCapture(HeadsetCaptureMode mode) { }
    public void SetScreenshot(ScreenshotMode mode) { }
    public void SetScreenshotCamera(bool on) { }
    public void SetSyncLayout(bool on) { }
    public void SetLanguageHotkey(string value) { }
    public void SetKeepMediaKeys(bool on) { }
    public void SetMouseCapture(bool on) { }
    public void SetMouseInVr(bool on) { }
    public void SetMouseVrHotkey(string hotkey) { }
    public void SetSensitivity(double value) { }
    public void SetClipboardMode(ClipboardMode mode) { }
    public void SendClipboardNow() { }
    public void SetIndicatorMode(IndicatorMode mode) { }
    public void SetIndicatorPosition(IndicatorPosition position) { }
    public void SetVrBanner(bool on) { }
    public void SetBatteryNotify(bool on) { }
    public void SetBatteryLowPercent(int percent) { }
    public void SetAwakeReminder(bool on) { }
    public void SetAutoSleep(bool on) { }
    public void SetAutoSleepMinutes(int minutes) { }
    public void SetUiLanguage(string tag) { }
    public void SetAutostart(bool on) { }
    public void OpenSetup() { }
    public void PauseHotkeys(bool paused) { }
}
