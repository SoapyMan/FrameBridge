using Microsoft.Win32;

namespace FrameBridge;

// The tray icon and its menu, with the settings window behind it. Grey: no
// Frame; blue: connected; orange: capturing (keys go to the Frame). What they
// do is Bridge's.
sealed class TrayApp : ApplicationContext, IShell
{
    readonly Bridge bridge_;
    readonly NotifyIcon tray_;
    readonly CaptureIndicator indicator_ = new();
    readonly ControlWindow control_;
    ToolStripMenuItem mouseVrItem_ = new();
    ToolStripMenuItem statusItem_ = new() { Enabled = false };
    ToolStripMenuItem captureItem_ = new();
    ToolStripMenuItem sleepItem_ = new();
    SettingsWindow? settingsWindow_;
    bool setupOpen_;
    bool exiting_;

    public TrayApp()
    {
        var ui = SynchronizationContext.Current as WindowsFormsSynchronizationContext
                 ?? throw new InvalidOperationException("TrayApp needs the UI thread's context");
        var settings = Settings.Load();
        Ui.Load(settings.UiLanguage);
        bridge_ = new Bridge(settings, new WindowsPlatform(), this, ui);
        SystemEvents.SessionSwitch += (_, _) => ui.Post(_ => bridge_.SetCapture(false), null);
        control_ = new ControlWindow(ExitThread);
        tray_ = new NotifyIcon { Icon = TrayIcon.Get(TrayIcon.Offline, null), Visible = true, ContextMenuStrip = BuildMenu() };
        tray_.MouseClick += (_, e) =>
        {
            // Either button opens the menu. NotifyIcon shows it only for the
            // right one; its own ShowContextMenu also brings the menu to the
            // front and closes it when clicking elsewhere.
            if (e.Button == MouseButtons.Left)
            {
                typeof(NotifyIcon).GetMethod("ShowContextMenu",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(tray_, null);
            }
        };
        bridge_.Start();
    }

    // Only what is toggled while working; everything else is in the
    // settings window.
    ContextMenuStrip BuildMenu()
    {
        statusItem_ = new ToolStripMenuItem { Enabled = false };
        captureItem_ = new ToolStripMenuItem();
        mouseVrItem_ = new ToolStripMenuItem(Ui.T("menu.mouse_vr"));
        var menu = new ContextMenuStrip();
        menu.Items.Add(statusItem_);
        menu.Items.Add(new ToolStripSeparator());
        captureItem_.Click += (_, _) => bridge_.SetCapture(!bridge_.Capturing);
        menu.Items.Add(captureItem_);
        mouseVrItem_.Click += (_, _) => bridge_.SetMouseInVr(!bridge_.Settings.MouseInVr);
        menu.Items.Add(mouseVrItem_);
        sleepItem_ = new ToolStripMenuItem(Ui.T("menu.sleep"));
        sleepItem_.Click += (_, _) => bridge_.SleepFrame();
        menu.Items.Add(sleepItem_);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Ui.T("menu.preferences"), null, (_, _) => ShowSettings());
        menu.Items.Add(Ui.T("menu.setup"), null, (_, _) => OpenSetup());
        menu.Items.Add(Ui.T("menu.reconnect"), null, (_, _) => bridge_.Link.Reconnect());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Ui.T("menu.exit"), null, (_, _) => ExitThread());
        menu.Opening += (_, _) => Update();
        return menu;
    }

    void ShowSettings()
    {
        if (settingsWindow_ == null || settingsWindow_.IsDisposed)
        {
            settingsWindow_ = new SettingsWindow(bridge_);
            settingsWindow_.FormClosed += (_, _) =>
            {
                bridge_.PauseHotkeys(false);
                settingsWindow_ = null;
            };
        }
        settingsWindow_.Show();
        settingsWindow_.Activate();
    }

    // --- IShell ----------------------------------------------------------------

    public IIndicator Indicator => indicator_;

    public void Update()
    {
        var capturing = bridge_.Capturing;
        tray_.Icon = TrayIcon.Get(
            capturing ? TrayIcon.Capturing : bridge_.Connected ? TrayIcon.Online : TrayIcon.Offline,
            bridge_.Battery, bridge_.BatteryLowPercent, bridge_.BatteryVeryLowPercent);
        statusItem_.Text = bridge_.StatusText;
        // The hotkeys in the menu's shortcut column: a tab in the text itself
        // isn't drawn as one there.
        captureItem_.Text = Ui.T(capturing ? "menu.capture.stop" : "menu.capture.start");
        captureItem_.ShortcutKeyDisplayString = bridge_.Settings.CaptureHotkey;
        captureItem_.Checked = capturing;
        captureItem_.Enabled = bridge_.Connected || capturing;
        mouseVrItem_.ShortcutKeyDisplayString = bridge_.Settings.MouseVrHotkey;
        mouseVrItem_.Checked = bridge_.Settings.MouseInVr;
        sleepItem_.Enabled = bridge_.Connected && bridge_.HeadsetOff; // never in front of someone's eyes
        settingsWindow_?.ShowValues();
        var tip = bridge_.TipText;
        tray_.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    public void Notify(string title, string text, int milliseconds, bool warning) =>
        tray_.ShowBalloonTip(milliseconds, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);

    public RgbaImage RenderForVr(string title, string detail, bool calm)
    {
        using var picture = CaptureIndicator.RenderForVr(title, detail, calm);
        return CaptureIndicator.ToRgba(picture);
    }

    public void OpenSetup()
    {
        if (setupOpen_)
        {
            return;
        }
        setupOpen_ = true;
        using var dialog = new SetupDialog(bridge_.Settings, bridge_.Link);
        dialog.ShowDialog();
        setupOpen_ = false;
        if (dialog.Changed)
        {
            bridge_.Link.Reconnect();
        }
        Update();
    }

    public bool OfferSetup(string messageKey)
    {
        if (setupOpen_)
        {
            return false;
        }
        if (MessageBox.Show(Ui.T(messageKey), "FrameBridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            OpenSetup();
        }
        return true;
    }

    public void SetAutostart(bool on) => Autostart.Set(on);

    public void LanguageChanged()
    {
        var old = tray_.ContextMenuStrip;
        tray_.ContextMenuStrip = BuildMenu();
        old?.Dispose();
        settingsWindow_?.Build();
    }

    protected override void ExitThreadCore()
    {
        if (exiting_)
        {
            return; // asked again, by the installer or Windows
        }
        exiting_ = true;
        tray_.Visible = false;
        bridge_.Dispose();
        indicator_.Dispose();
        settingsWindow_?.Dispose();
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
