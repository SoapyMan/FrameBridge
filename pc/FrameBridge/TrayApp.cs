using System.Diagnostics;
using Microsoft.Win32;

namespace FrameBridge;

// The tray icon and its menu, with the settings window behind it. Grey: no
// Frame; blue: connected; orange: capturing (keys go to the Frame).
sealed class TrayApp : ApplicationContext, ISettingsActions
{
    readonly Settings settings_;
    readonly AgentLink link_;
    readonly KeyboardCapture capture_;
    readonly MouseCapture mouse_;
    ToolStripMenuItem mouseVrItem_ = new();
    SettingsWindow? settingsWindow_;
    readonly ClipboardSync clipboard_;
    readonly NotifyIcon tray_;
    readonly SynchronizationContext ui_;
    readonly BatteryWatch battery_ = new();
    // Looks whether the headset was left awake; the alerts about the charge
    // come with the agent's reports instead.
    readonly System.Windows.Forms.Timer batteryTimer_ = new() { Interval = 15000 };
    readonly System.Windows.Forms.Timer batterySend_ = new() { Interval = 1000 };
    ToolStripMenuItem statusItem_ = new() { Enabled = false };
    ToolStripMenuItem captureItem_ = new();
    ToolStripMenuItem sleepItem_ = new();
    PanelState panel_ = PanelState.None;
    // Capture the panel turned on, which its closing turns off again. A
    // capture the user started or ended by hand is theirs.
    bool autoCaptured_;
    readonly CaptureIndicator indicator_ = new();
    readonly ControlWindow control_;
    bool exiting_;
    // Takes the VR banner away after a few seconds: in the headset it would
    // cover what the wearer looks at for the whole capture.
    readonly System.Windows.Forms.Timer vrHide_ = new() { Interval = 2000 };
    ulong clipboardSeq_;
    string agentStatus_ = "";

    public TrayApp()
    {
        ui_ = SynchronizationContext.Current as WindowsFormsSynchronizationContext
              ?? throw new InvalidOperationException("TrayApp needs the UI thread's context");
        settings_ = Settings.Load();
        Ui.Load(settings_.UiLanguage);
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
        capture_.SetMouseVrHotkey(ParseMouseVrHotkey());
        capture_.MouseVrHotkeyPressed += () => SetMouseInVr(!settings_.MouseInVr);
        capture_.TakesScreenshots = settings_.Screenshot != ScreenshotMode.Off;
        capture_.ScreenshotPressed += TakeScreenshot;
        link_.PictureReceived += png => ui_.Post(_ => OnPicture(png), null);
        capture_.SetLanguageHotkey(settings_.LanguageHotkey);
        capture_.LanguageSwitched += NextLayout;
        link_.PanelReceived += panel => ui_.Post(_ => OnPanel(panel), null);
        link_.HeadsetReceived += (worn, controllers) => ui_.Post(_ => OnHeadset(worn, controllers), null);
        link_.BatteryReceived += battery => ui_.Post(_ => OnBattery(battery), null);
        link_.AddressFound += address => ui_.Post(_ =>
        {
            settings_.Host = address; // kept for when the Frame isn't heard
            settings_.Save();
            UpdateUi();
        }, null);
        link_.StateChanged += state => ui_.Post(_ => OnLinkState(state), null);
        link_.SetupNeeded += reason => ui_.Post(_ => OfferSetup(reason == SetupReason.NoAgent ? "offer.no_agent" : "offer.no_login"), null);
        link_.Connected += () => ui_.Post(_ =>
        {
            SendBatteryWarnings();
            CheckAgentVersion();
        }, null);
        link_.StatusReceived += text => ui_.Post(_ => { agentStatus_ = text; UpdateUi(); }, null);
        link_.ClipboardReceived += text => ui_.Post(_ => clipboard_.FromFrame(text), null);
        SystemEvents.SessionSwitch += (_, _) => ui_.Post(_ => SetCapture(false), null);

        control_ = new ControlWindow(ExitThread);
        indicator_.Position = settings_.IndicatorPosition;
        tray_ = new NotifyIcon { Icon = TrayIcon.Get(TrayIcon.Offline, null), Visible = true, ContextMenuStrip = BuildMenu() };
        vrHide_.Tick += (_, _) => HideVrBanner();
        battery_.LowPercent = settings_.BatteryLowPercent;
        battery_.AwakeLimit = TimeSpan.FromMinutes(settings_.AwakeAfterMinutes);
        batteryTimer_.Tick += (_, _) =>
        {
            if (settings_.AwakeReminder && battery_.LeftAwake(DateTime.UtcNow))
            {
                NotifyBattery(BatteryAlert.LeftAwake);
            }
        };
        batteryTimer_.Start();
        batterySend_.Tick += (_, _) => SendBatteryWarnings();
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
        UpdateUi();
        link_.Start();
        if (string.IsNullOrWhiteSpace(settings_.Host))
        {
            ui_.Post(_ => Setup(), null); // first start: nowhere to connect yet
        }
    }

    Hotkey? ParseMouseVrHotkey()
    {
        if (string.IsNullOrWhiteSpace(settings_.MouseVrHotkey))
        {
            return null;
        }
        try
        {
            return Hotkey.Parse(settings_.MouseVrHotkey);
        }
        catch (FormatException error)
        {
            Log.Write("bad MouseVrHotkey, none: " + error.Message);
            return null;
        }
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
        captureItem_.Click += (_, _) => SetCapture(!capture_.Capturing);
        menu.Items.Add(captureItem_);
        mouseVrItem_.Click += (_, _) => SetMouseInVr(!settings_.MouseInVr);
        menu.Items.Add(mouseVrItem_);
        sleepItem_ = new ToolStripMenuItem(Ui.T("menu.sleep"));
        sleepItem_.Click += (_, _) => link_.Send(Protocol.Frame(Protocol.Sleep, ReadOnlySpan<byte>.Empty));
        menu.Items.Add(sleepItem_);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Ui.T("menu.preferences"), null, (_, _) => ShowSettings());
        menu.Items.Add(Ui.T("menu.setup"), null, (_, _) => Setup());
        menu.Items.Add(Ui.T("menu.reconnect"), null, (_, _) => link_.Reconnect());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Ui.T("menu.exit"), null, (_, _) => ExitThread());
        menu.Opening += (_, _) => UpdateUi();
        return menu;
    }

    void ShowSettings()
    {
        if (settingsWindow_ == null || settingsWindow_.IsDisposed)
        {
            settingsWindow_ = new SettingsWindow(this);
            settingsWindow_.FormClosed += (_, _) =>
            {
                PauseHotkeys(false);
                settingsWindow_ = null;
            };
        }
        settingsWindow_.Show();
        settingsWindow_.Activate();
    }

    // --- ISettingsActions: each change applies at once and is saved --------

    public Settings Settings => settings_;

    public string FrameDescription =>
        string.IsNullOrWhiteSpace(settings_.Host) ? Ui.T("status.no_address")
        : settings_.FrameName.Length > 0 ? $"{settings_.FrameName} ({settings_.Host})"
                                          : settings_.Host;

    public void SetCaptureHotkey(string hotkey)
    {
        try
        {
            capture_.SetHotkey(Hotkey.Parse(hotkey));
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            UpdateUi();
            return;
        }
        settings_.CaptureHotkey = hotkey;
        settings_.Save();
        if (capture_.Capturing)
        {
            Indicate(true);
        }
        UpdateUi();
    }

    public void SetMouseVrHotkey(string hotkey)
    {
        settings_.MouseVrHotkey = hotkey;
        capture_.SetMouseVrHotkey(ParseMouseVrHotkey());
        settings_.Save();
        UpdateUi();
    }

    public void SetAutoCapture(AutoCaptureMode mode)
    {
        settings_.AutoCapture = mode;
        settings_.Save();
        UpdateUi();
    }

    public void SetHeadsetCapture(HeadsetCaptureMode mode)
    {
        settings_.HeadsetCapture = mode;
        settings_.Save();
        UpdateUi();
    }

    public void SetSyncLayout(bool on)
    {
        settings_.SyncLayout = on;
        settings_.Save();
        if (capture_.Capturing)
        {
            SendLayout();
            if (!on)
            {
                link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", "") }));
            }
        }
        UpdateUi();
    }

    public void SetLanguageHotkey(string value)
    {
        settings_.LanguageHotkey = value;
        settings_.Save();
        capture_.SetLanguageHotkey(value);
        UpdateUi();
    }

    public void SetKeepMediaKeys(bool on)
    {
        settings_.KeepMediaKeysOnPc = on;
        settings_.Save();
        capture_.IncludeMedia = !on;
        UpdateUi();
    }

    public void SetSensitivity(double value)
    {
        settings_.MouseSensitivity = value;
        settings_.Save();
        mouse_.Sensitivity = value;
    }

    public void SendClipboardNow()
    {
        if (link_.State == LinkState.Connected && settings_.Clipboard is ClipboardMode.ToFrame or ClipboardMode.Both)
        {
            clipboard_.SendCurrent(true);
        }
    }

    public void SetIndicatorPosition(IndicatorPosition position)
    {
        settings_.IndicatorPosition = position;
        settings_.Save();
        indicator_.Position = position;
        if (capture_.Capturing)
        {
            Indicate(true);
        }
    }

    public void SetVrBanner(bool on)
    {
        settings_.VrBanner = on;
        settings_.Save();
        SendVrBanner(capture_.Capturing);
    }

    public void SetBatteryNotify(bool on)
    {
        settings_.BatteryNotify = on;
        settings_.Save();
        SendBatteryWarningsSoon();
        UpdateUi();
    }

    public void SetBatteryLowPercent(int percent)
    {
        settings_.BatteryLowPercent = percent;
        settings_.Save();
        battery_.LowPercent = percent; // from the next report on, not at once
        SendBatteryWarningsSoon();
        UpdateUi();
    }

    public void SetAutoSleep(bool on)
    {
        settings_.AutoSleep = on;
        ApplyAutoSleep();
    }

    public void SetAutoSleepMinutes(int minutes)
    {
        settings_.AutoSleepMinutes = minutes;
        ApplyAutoSleep();
    }

    void ApplyAutoSleep()
    {
        settings_.Save();
        battery_.AwakeLimit = TimeSpan.FromMinutes(settings_.AwakeAfterMinutes);
        SendBatteryWarningsSoon();
        UpdateUi();
    }

    public void SetAwakeReminder(bool on)
    {
        settings_.AwakeReminder = on;
        settings_.Save();
    }

    public void SetAutostart(bool on)
    {
        Autostart.Set(on);
        UpdateUi();
    }

    public void OpenSetup() => Setup();

    public void PauseHotkeys(bool paused) => capture_.HotkeysPaused = paused;

    public void SetMouseInVr(bool on)
    {
        settings_.MouseInVr = on;
        settings_.Save();
        Log.Write(on ? "mouse in VR on" : "mouse in VR off");
        link_.Send(Protocol.SettingsFrame(new[]
        {
            new KeyValuePair<string, string>("mouse", Settings.MouseName(on)),
        }));
        if (settings_.VrBanner)
        {
            using var picture = CaptureIndicator.RenderForVr(Ui.T(on ? "banner.mouse_vr.on" : "banner.mouse_vr.off"),
                settings_.MouseVrHotkey.Length > 0 ? Ui.T("banner.mouse_vr.detail", settings_.MouseVrHotkey) : "", true);
            ShowVrBanner(picture);
        }
        UpdateUi();
    }

    void TakeScreenshot(bool other)
    {
        HideVrBanner(); // not in the picture
        var camera = settings_.ScreenshotCamera != other;
        Log.Write(camera ? "screenshot" : "screenshot without the room");
        link_.Send(Protocol.Frame(Protocol.Screenshot, new[] { camera ? (byte)1 : (byte)0 }));
    }

    void OnPicture(byte[]? png)
    {
        var saved = png != null && Screenshots.Keep(png, settings_);
        if (settings_.VrBanner && capture_.Capturing)
        {
            using var picture = CaptureIndicator.RenderForVr(Ui.T(saved ? "banner.screenshot" : "banner.screenshot.failed"),
                saved ? Ui.T(settings_.Screenshot switch
                {
                    ScreenshotMode.Clipboard => "banner.screenshot.clipboard",
                    ScreenshotMode.File => "banner.screenshot.file",
                    _ => "banner.screenshot.both",
                }) : "", saved);
            ShowVrBanner(picture);
        }
        else if (!saved)
        {
            tray_.ShowBalloonTip(3000, "FrameBridge", Ui.T("banner.screenshot.failed"), ToolTipIcon.Warning);
        }
    }

    public void SetScreenshot(ScreenshotMode mode)
    {
        settings_.Screenshot = mode;
        settings_.Save();
        capture_.TakesScreenshots = mode != ScreenshotMode.Off;
    }

    public void SetScreenshotCamera(bool on)
    {
        settings_.ScreenshotCamera = on;
        settings_.Save();
    }

    // Tells the agent whether the PC's keyboard goes to it now, so it keeps
    // the Frame's Wi-Fi awake, and whether the mouse does, so the laser
    // shows where the wearer looks at once, not at the first motion.
    void SendCaptured() =>
        link_.Send(Protocol.SettingsFrame(new[]
        {
            new KeyValuePair<string, string>("captured", capture_.Capturing ? "1" : "0"),
            new KeyValuePair<string, string>("mouse_captured", mouse_.Capturing ? "1" : "0"),
        }));

    public void SetClipboardMode(ClipboardMode mode)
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

    void OnBattery(Battery battery)
    {
        foreach (var alert in battery_.OnBattery(battery, DateTime.UtcNow))
        {
            if (settings_.BatteryNotify)
            {
                NotifyBattery(alert);
            }
        }
        UpdateUi();
    }

    void NotifyBattery(BatteryAlert alert)
    {
        var (key, warning) = alert switch
        {
            BatteryAlert.Low => ("battery.low", true),
            BatteryAlert.VeryLow => ("battery.very_low", true),
            BatteryAlert.Full => ("battery.full", false),
            BatteryAlert.WeakCharger => ("battery.weak_charger", true),
            _ => ("battery.left_awake", true),
        };
        var title = Ui.T(key, battery_.Last?.Percent ?? 0);
        var detail = Ui.T(key + ".detail");
        Log.Write("battery: " + alert + " at " + battery_.Last?.Percent + "%");
        tray_.ShowBalloonTip(10000, title, detail, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        // Windows' notifications aren't seen in the headset. A low battery
        // the Frame tells there itself (SendBatteryWarnings).
        if (alert == BatteryAlert.WeakCharger && settings_.VrBanner && capture_.Capturing)
        {
            using var picture = CaptureIndicator.RenderForVr(title, detail, false);
            ShowVrBanner(picture);
        }
    }

    // The Frame warns in the headset by itself, also while this PC is off:
    // it keeps when to do so and the pictures, drawn here in this language.
    void SendBatteryWarnings()
    {
        batterySend_.Stop();
        link_.Send(Protocol.SettingsFrame(new[]
        {
            new KeyValuePair<string, string>("battery_notify", settings_.BatteryNotify ? "1" : "0"),
            new KeyValuePair<string, string>("battery_low", battery_.LowPercent.ToString()),
            new KeyValuePair<string, string>("sleep_minutes", settings_.AutoSleep ? settings_.AutoSleepMinutes.ToString() : "0"),
        }));
        // "20% or less": the Frame can't write the number of the moment.
        using var low = CaptureIndicator.RenderForVr(Ui.T("battery.vr", battery_.LowPercent), Ui.T("battery.low.detail"), false);
        link_.Send(Protocol.BatteryBannerFrame(1, low));
        using var veryLow = CaptureIndicator.RenderForVr(Ui.T("battery.vr", battery_.VeryLowPercent), Ui.T("battery.very_low.detail"), false);
        link_.Send(Protocol.BatteryBannerFrame(2, veryLow));
    }

    // Not at every step of the slider.
    void SendBatteryWarningsSoon()
    {
        batterySend_.Stop();
        batterySend_.Start();
    }

    // "64%, charging"; without a connection, what was last heard and when.
    string BatteryText()
    {
        if (battery_.Last is not { } battery)
        {
            return "";
        }
        if (link_.State != LinkState.Connected)
        {
            return Ui.T("status.battery.last", battery.Percent, battery_.LastAt.ToLocalTime().ToString("t"));
        }
        return battery.State switch
        {
            BatteryState.Charging => Ui.T("status.battery.charging", battery.Percent),
            BatteryState.Full => Ui.T("status.battery.full", battery.Percent),
            _ => battery.Percent + "%",
        };
    }

    bool headsetOff_; // the Frame says its headset is off
    bool? lastWorn_;  // what it last said, kept while the link is down
    DateTime lostAt_ = DateTime.MaxValue; // when the link went down, if it is

    // Nobody types into a headset lying on the desk: its keyboard and mouse
    // come back to the PC, and a keyboard opening there doesn't take them.
    void OnHeadset(bool worn, bool controllers)
    {
        // A reconnection repeats what was known: only a headset last seen
        // off, never seen or long out of reach (asleep) has just gone on.
        var wentOn = worn && (lastWorn_ != true || DateTime.UtcNow - lostAt_ > TimeSpan.FromMinutes(1));
        lastWorn_ = worn;
        battery_.OnHeadset(worn, DateTime.UtcNow);
        lostAt_ = DateTime.MaxValue;
        headsetOff_ = !worn;
        Log.Write((worn ? "headset on" : "headset off") + (controllers ? ", controllers on" : ", controllers off"));
        if (wentOn && !capture_.Capturing &&
            (settings_.HeadsetCapture == HeadsetCaptureMode.Always ||
             (settings_.HeadsetCapture == HeadsetCaptureMode.ControllersOff && !controllers)))
        {
            SetCapture(true); // as by the hotkey: the mouse too, until released
        }
        if (!worn && capture_.Capturing)
        {
            SetCapture(false);
            if (settings_.CaptureIndicator == IndicatorMode.Overlay)
            {
                indicator_.ShowMessage(Ui.T("banner.headset_off"), Ui.T("banner.headset_off.detail"), 2000);
            }
        }
        UpdateUi();
    }

    void Setup()
    {
        if (setupOpen_)
        {
            return;
        }
        setupOpen_ = true;
        using var dialog = new SetupDialog(settings_, link_);
        dialog.ShowDialog();
        setupOpen_ = false;
        if (dialog.Changed)
        {
            link_.Reconnect();
        }
        UpdateUi();
    }

    bool setupOpen_;
    bool setupOffered_; // once per run: a Frame that stays so isn't asked about again

    void OfferSetup(string message)
    {
        if (setupOpen_ || setupOffered_)
        {
            return;
        }
        setupOffered_ = true;
        if (MessageBox.Show(Ui.T(message), "FrameBridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            Setup();
        }
    }

    // An agent older than the Frame package next to the helper: offer the update.
    void CheckAgentVersion()
    {
        var parts = link_.AgentInfo.Split(' '); // "framebridge-agent 0.6.0 keys=…"
        var package = SetupDialog.PackageVersion();
        if (parts.Length >= 2 && parts[0] == "framebridge-agent" && Version.TryParse(parts[1], out var agent) &&
            package != null && agent < package)
        {
            OfferSetup("offer.update");
        }
    }

    public void SetUiLanguage(string tag)
    {
        settings_.UiLanguage = tag;
        settings_.Save();
        Ui.Load(tag);
        var old = tray_.ContextMenuStrip;
        tray_.ContextMenuStrip = BuildMenu();
        old?.Dispose();
        settingsWindow_?.Build();
        SendBatteryWarningsSoon();
        UpdateUi();
        if (capture_.Capturing)
        {
            Indicate(true);
        }
    }

    public void SetMouseCapture(bool on)
    {
        settings_.CaptureMouse = on;
        settings_.Save();
        if (capture_.Capturing)
        {
            mouse_.SetCapturing(on);
            link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
            SendCaptured();
            Indicate(true);
        }
        UpdateUi();
    }

    public void SetIndicatorMode(IndicatorMode mode)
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
        SendVrBanner(capturing);
        var hotkey = settings_.CaptureHotkey;
        switch (settings_.CaptureIndicator)
        {
        case IndicatorMode.Overlay when capturing:
            indicator_.ShowCapturing(hotkey, mouse_.Capturing, LayoutName());
            break;
        case IndicatorMode.Overlay when lost:
            indicator_.ShowMessage(Ui.T("banner.lost"), Ui.T("banner.lost.detail"), 3000, true);
            break;
        case IndicatorMode.Overlay:
            indicator_.ShowMessage(Ui.T("banner.released"), Ui.T("banner.released.detail", hotkey), 1500);
            break;
        case IndicatorMode.Notification:
            tray_.ShowBalloonTip(capturing ? 3000 : 1500, "FrameBridge",
                capturing ? Ui.T(mouse_.Capturing ? "notify.keyboard_mouse" : "notify.keyboard", hotkey)
                : lost ? Ui.T("notify.lost")
                       : Ui.T("notify.released"),
                lost ? ToolTipIcon.Warning : ToolTipIcon.Info);
            break;
        }
    }

    // The banner in the headset: drawn here, shown by the agent while
    // capturing; the same picture whatever the screen banner's mode.
    void SendVrBanner(bool capturing)
    {
        if (!capturing || !settings_.VrBanner)
        {
            HideVrBanner();
            return;
        }
        using var picture = CaptureIndicator.RenderCapturingForVr(settings_.CaptureHotkey, mouse_.Capturing, LayoutName());
        ShowVrBanner(picture);
    }

    void ShowVrBanner(Bitmap picture)
    {
        link_.Send(Protocol.BannerFrame(picture));
        vrHide_.Stop();
        vrHide_.Start();
    }

    void HideVrBanner()
    {
        vrHide_.Stop();
        link_.Send(Protocol.BannerFrame(null));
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
        SendVrBanner(true);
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
            tray_.ShowBalloonTip(2000, "FrameBridge", Ui.T("notify.no_link"), ToolTipIcon.Warning);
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
        SendCaptured();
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
            battery_.OnLinkLost(DateTime.UtcNow);
            if (lostAt_ == DateTime.MaxValue)
            {
                lostAt_ = DateTime.UtcNow;
            }
            agentStatus_ = "";
        }
        UpdateUi();
    }

    void UpdateUi()
    {
        var connected = link_.State == LinkState.Connected;
        var hotkey = settings_.CaptureHotkey;
        tray_.Icon = TrayIcon.Get(
            capture_.Capturing ? TrayIcon.Capturing : connected ? TrayIcon.Online : TrayIcon.Offline,
            connected ? battery_.Last : null, battery_.LowPercent, battery_.VeryLowPercent);
        var state = link_.State switch
        {
            LinkState.Connected => Ui.T("status.connected"),
            LinkState.Connecting => Ui.T("status.connecting"),
            _ when string.IsNullOrWhiteSpace(settings_.Host) => Ui.T("status.no_address"),
            _ => Ui.T("status.searching"),
        };
        var battery = BatteryText();
        if (battery.Length > 0)
        {
            state += ", " + battery;
        }
        if (connected && headsetOff_)
        {
            state += ", " + Ui.T("status.headset_off");
        }
        if (connected && panel_.Shown)
        {
            state += ", " + Ui.T("status.keyboard_open");
        }
        if (capture_.Capturing && LayoutName().Length > 0)
        {
            state += ", " + Ui.T("status.language", LayoutName());
        }
        statusItem_.Text = agentStatus_.Length > 0 ? state + " (" + agentStatus_ + ")" : state;
        // The hotkeys in the menu's shortcut column: a tab in the text itself
        // isn't drawn as one there.
        captureItem_.Text = Ui.T(capture_.Capturing ? "menu.capture.stop" : "menu.capture.start");
        captureItem_.ShortcutKeyDisplayString = hotkey;
        captureItem_.Checked = capture_.Capturing;
        captureItem_.Enabled = connected || capture_.Capturing;
        mouseVrItem_.ShortcutKeyDisplayString = settings_.MouseVrHotkey;
        mouseVrItem_.Checked = settings_.MouseInVr;
        sleepItem_.Enabled = connected && headsetOff_; // never in front of someone's eyes
        settingsWindow_?.ShowValues();
        var tip = capture_.Capturing ? Ui.T("tip.capturing") + (battery.Length > 0 ? ", " + battery : "")
                                      : "FrameBridge: " + state;
        tray_.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    protected override void ExitThreadCore()
    {
        if (exiting_)
        {
            return; // asked again, by the installer or Windows
        }
        exiting_ = true;
        capture_.SetCapturing(false);
        mouse_.SetCapturing(false);
        link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
        tray_.Visible = false;
        mouse_.Dispose();
        indicator_.Dispose();
        capture_.Dispose();
        clipboard_.Dispose();
        link_.Dispose();
        settingsWindow_?.Dispose();
        vrHide_.Dispose();
        batteryTimer_.Dispose();
        batterySend_.Dispose();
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
