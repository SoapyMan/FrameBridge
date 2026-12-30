namespace FrameBridge;

// What FrameBridge does on the PC, whatever the system and its windows: starts
// and ends capture, keeps the agent told, warns about the battery and applies
// settings. The platform gives it keys, mouse, clipboard and layouts, the
// shell shows it. Lives on the UI thread; the link's and the hooks' events are
// queued to that thread or straight to the link.
sealed class Bridge : ISettingsActions, IDisposable
{
    readonly Settings settings_;
    readonly IPlatform platform_;
    readonly IShell shell_;
    readonly SynchronizationContext ui_;
    readonly AgentLink link_;
    readonly KeyRouter keys_;
    readonly IDisposable keyboard_;
    readonly IMouseCapture mouse_;
    readonly IClipboard clipboardPort_;
    readonly ClipboardSync clipboard_;
    readonly BatteryWatch battery_ = new();
    readonly HeadsetSound? sound_;
    // Looks whether the headset was left awake; the alerts about the charge
    // come with the agent's reports instead.
    readonly UiTimer batteryTimer_;
    readonly UiTimer batterySend_;
    // Takes the VR banner away after a few seconds: in the headset it would
    // cover what the wearer looks at for the whole capture.
    readonly UiTimer vrHide_;
    PanelState panel_ = PanelState.None;
    // Capture the panel turned on, which its closing turns off again. A
    // capture the user started or ended by hand is theirs.
    bool autoCaptured_;
    ulong clipboardSeq_;
    string agentStatus_ = "";

    // On the UI thread. Nothing is shown and no connection made before Start().
    public Bridge(Settings settings, IPlatform platform, IShell shell, SynchronizationContext ui)
    {
        settings_ = settings;
        platform_ = platform;
        shell_ = shell;
        ui_ = ui;
        link_ = new AgentLink(() => settings_);
        if (platform_.Sound is { } outputs)
        {
            sound_ = new HeadsetSound(outputs, settings_.SoundOutputs, settings_.Save);
            ObserveSound();
        }
        batteryTimer_ = new UiTimer(ui_, TimeSpan.FromSeconds(15), () =>
        {
            ObserveSound();
            if (settings_.AwakeReminder && battery_.LeftAwake(DateTime.UtcNow))
            {
                NotifyBattery(BatteryAlert.LeftAwake);
            }
        });
        batterySend_ = new UiTimer(ui_, TimeSpan.FromSeconds(1), SendBatteryWarnings);
        vrHide_ = new UiTimer(ui_, TimeSpan.FromSeconds(2), HideVrBanner);
        battery_.LowPercent = settings_.BatteryLowPercent;
        battery_.AwakeLimit = TimeSpan.FromMinutes(settings_.AwakeAfterMinutes);

        keys_ = new KeyRouter(ui_)
        {
            IncludeMedia = !settings_.KeepMediaKeysOnPc,
            TakesScreenshots = settings_.Screenshot != ScreenshotMode.Off,
        };
        keys_.SetHotkey(ParseHotkey());
        keys_.SetMouseVrHotkey(ParseMouseVrHotkey());
        keys_.SetLanguageHotkey(settings_.LanguageHotkey);
        keys_.Key += (code, down) => link_.Send(Protocol.KeyFrame(code, down));
        keys_.HotkeyPressed += () => SetCapture(!keys_.Capturing);
        keys_.MouseVrHotkeyPressed += () => SetMouseInVr(!settings_.MouseInVr);
        keys_.ScreenshotPressed += TakeScreenshot;
        keys_.LanguageSwitched += NextLayout;
        keys_.CaptureLost += OnCaptureLost;

        clipboardPort_ = platform_.OpenClipboard();
        clipboard_ = new ClipboardSync(clipboardPort_, text => link_.Send(Protocol.ClipboardFrame(++clipboardSeq_, text)))
        {
            Mode = settings_.Clipboard,
        };
        mouse_ = platform_.CaptureMouse();
        mouse_.Sensitivity = settings_.MouseSensitivity;
        mouse_.Moved += (dx, dy) => link_.Send(Protocol.PairFrame(Protocol.MouseMove, dx, dy));
        mouse_.Wheel += (v, h) => link_.Send(Protocol.PairFrame(Protocol.MouseWheel, v, h));
        mouse_.Button += (button, down) => link_.Send(Protocol.ButtonFrame(button, down));

        link_.PictureReceived += png => Post(() => OnPicture(png));
        link_.PanelReceived += panel => Post(() => OnPanel(panel));
        link_.HeadsetReceived += (worn, controllers) => Post(() => OnHeadset(worn, controllers));
        link_.BatteryReceived += battery => Post(() => OnBattery(battery));
        link_.AddressFound += address => Post(() =>
        {
            settings_.Host = address; // kept for when the Frame isn't heard
            settings_.Save();
            shell_.Update();
        });
        link_.StateChanged += state => Post(() => OnLinkState(state));
        link_.SetupNeeded += reason => Post(() => OfferSetup(reason == SetupReason.NoAgent ? "offer.no_agent" : "offer.no_login"));
        link_.Connected += () => Post(() =>
        {
            SendBatteryWarnings();
            CheckAgentVersion();
        });
        link_.StatusReceived += text => Post(() =>
        {
            if (text.StartsWith("console: "))
            {
                OnConsole(text);
                return;
            }
            if (text == "capture: taken")
            {
                OnCaptureTaken();
                return;
            }
            agentStatus_ = text;
            shell_.Update();
        });
        link_.ClipboardReceived += text => Post(() => clipboard_.FromFrame(text));
        keyboard_ = platform_.CaptureKeyboard(keys_); // last: from here on keys arrive
    }

    void ObserveSound()
    {
        if (settings_.SoundFollowsHeadset)
        {
            sound_?.Observe();
        }
    }

    void Post(Action action) => ui_.Post(_ => action(), null);

    // Once the shell can show things.
    public void Start()
    {
        shell_.Indicator.Position = settings_.IndicatorPosition;
        batteryTimer_.Start();
        shell_.Update();
        link_.Start();
        if (string.IsNullOrWhiteSpace(settings_.Host))
        {
            Post(shell_.OpenSetup); // first start: nowhere to connect yet
        }
    }

    // --- what the shell shows ------------------------------------------------

    public AgentLink Link => link_;
    public bool Capturing => keys_.Capturing;
    public bool Connected => link_.State == LinkState.Connected;
    public bool HeadsetOff => headsetOff_;
    // For the icon: the charge while it is known to be so, and what is low.
    public Battery? Battery => Connected ? battery_.Last : null;
    public int BatteryLowPercent => battery_.LowPercent;
    public int BatteryVeryLowPercent => battery_.VeryLowPercent;

    // "Connected, 64%, …" with what the agent says of itself.
    public string StatusText => agentStatus_.Length > 0 ? StateText() + " (" + agentStatus_ + ")" : StateText();

    // The icon's tooltip.
    public string TipText
    {
        get
        {
            var battery = BatteryText();
            return keys_.Capturing ? Ui.T("tip.capturing") + (battery.Length > 0 ? ", " + battery : "")
                                   : "FrameBridge: " + StateText();
        }
    }

    string StateText()
    {
        var connected = Connected;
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
        if (keys_.Capturing && LayoutName().Length > 0)
        {
            state += ", " + Ui.T("status.language", LayoutName());
        }
        return state;
    }

    public void SleepFrame() => link_.Send(Protocol.Frame(Protocol.Sleep, ReadOnlySpan<byte>.Empty));

    Hotkey? ParseMouseVrHotkey()
    {
        if (string.IsNullOrWhiteSpace(settings_.MouseVrHotkey))
        {
            return null;
        }
        try
        {
            return Hotkey.Parse(settings_.MouseVrHotkey, platform_.KeyCode);
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            Log.Write("bad MouseVrHotkey, none: " + error.Message);
            return null;
        }
    }

    Hotkey ParseHotkey()
    {
        try
        {
            return Hotkey.Parse(settings_.CaptureHotkey, platform_.KeyCode);
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            Log.Write($"bad CaptureHotkey, using {Settings.DefaultCaptureHotkey}: {error.Message}");
            return Hotkey.Parse(Settings.DefaultCaptureHotkey, platform_.KeyCode);
        }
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
            keys_.SetHotkey(Hotkey.Parse(hotkey, platform_.KeyCode));
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            shell_.Update();
            return;
        }
        settings_.CaptureHotkey = hotkey;
        settings_.Save();
        if (keys_.Capturing)
        {
            Indicate(true);
        }
        shell_.Update();
    }

    public void SetMouseVrHotkey(string hotkey)
    {
        settings_.MouseVrHotkey = hotkey;
        keys_.SetMouseVrHotkey(ParseMouseVrHotkey());
        settings_.Save();
        shell_.Update();
    }

    public void SetAutoCapture(AutoCaptureMode mode)
    {
        settings_.AutoCapture = mode;
        settings_.Save();
        shell_.Update();
    }

    public void SetHeadsetCapture(HeadsetCaptureMode mode)
    {
        settings_.HeadsetCapture = mode;
        settings_.Save();
        shell_.Update();
    }

    public void SetSyncLayout(bool on)
    {
        settings_.SyncLayout = on;
        settings_.Save();
        if (keys_.Capturing)
        {
            SendLayout();
            if (!on)
            {
                link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", "") }));
            }
        }
        shell_.Update();
    }

    public void SetLanguageHotkey(string value)
    {
        settings_.LanguageHotkey = value;
        settings_.Save();
        keys_.SetLanguageHotkey(value);
        shell_.Update();
    }

    public void SetKeepMediaKeys(bool on)
    {
        settings_.KeepMediaKeysOnPc = on;
        settings_.Save();
        keys_.IncludeMedia = !on;
        shell_.Update();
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
        shell_.Indicator.Position = position;
        if (keys_.Capturing)
        {
            Indicate(true);
        }
    }

    public void SetVrBanner(bool on)
    {
        settings_.VrBanner = on;
        settings_.Save();
        if (on && keys_.Capturing)
        {
            SendVrBanner(true);
        }
        else
        {
            HideVrBanner();
        }
    }

    public void SetBatteryNotify(bool on)
    {
        settings_.BatteryNotify = on;
        settings_.Save();
        SendBatteryWarningsSoon();
        shell_.Update();
    }

    public void SetBatteryLowPercent(int percent)
    {
        settings_.BatteryLowPercent = percent;
        settings_.Save();
        battery_.LowPercent = percent; // from the next report on, not at once
        SendBatteryWarningsSoon();
        shell_.Update();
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
        shell_.Update();
    }

    public void SetAwakeReminder(bool on)
    {
        settings_.AwakeReminder = on;
        settings_.Save();
    }

    public void SetAutostart(bool on)
    {
        shell_.SetAutostart(on);
        shell_.Update();
    }

    public void OpenSetup() => shell_.OpenSetup();

    public void PauseHotkeys(bool paused) => keys_.HotkeysPaused = paused;

    void SwitchMouse(bool inVr)
    {
        settings_.MouseInVr = inVr;
        settings_.Save();
        Log.Write(inVr ? "mouse in VR on" : "mouse in VR off");
        link_.Send(Protocol.SettingsFrame(new[]
        {
            new KeyValuePair<string, string>("mouse", Settings.MouseName(inVr)),
        }));
    }

    public void SetMouseInVr(bool on)
    {
        SwitchMouse(on);
        if (settings_.VrBanner)
        {
            var picture = VrBanner.Render(Ui.T(on ? "banner.mouse_vr.on" : "banner.mouse_vr.off"),
                settings_.MouseVrHotkey.Length > 0 ? Ui.T("banner.mouse_vr.detail", settings_.MouseVrHotkey) : "", BannerKind.Message);
            ShowVrBanner(picture);
        }
        shell_.Update();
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
        var saved = png != null && Screenshots.Keep(png, settings_, clipboardPort_);
        if (settings_.VrBanner && keys_.Capturing)
        {
            var picture = VrBanner.Render(Ui.T(saved ? "banner.screenshot" : "banner.screenshot.failed"),
                saved ? Ui.T(settings_.Screenshot switch
                {
                    ScreenshotMode.Clipboard => "banner.screenshot.clipboard",
                    ScreenshotMode.File => "banner.screenshot.file",
                    _ => "banner.screenshot.both",
                }) : "", saved ? BannerKind.Message : BannerKind.Warning);
            ShowVrBanner(picture);
        }
        else if (!saved)
        {
            shell_.Notify("FrameBridge", Ui.T("banner.screenshot.failed"), 3000, warning: true);
        }
    }

    public void SetScreenshot(ScreenshotMode mode)
    {
        settings_.Screenshot = mode;
        settings_.Save();
        keys_.TakesScreenshots = mode != ScreenshotMode.Off;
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
            new KeyValuePair<string, string>("captured", keys_.Capturing ? "1" : "0"),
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
        shell_.Update();
    }


    // The Frame keyboard opened or closed: take the PC's keyboard while it
    // is open, unless the user said otherwise.
    void OnPanel(PanelState panel)
    {
        var opened = panel.Shown && !panel_.Shown;
        var closed = !panel.Shown && panel_.Shown;
        panel_ = panel;
        if (opened && !keys_.Capturing && !headsetOff_ && settings_.AutoCapture != AutoCaptureMode.Off &&
            !(panel.Stream && settings_.AutoCapture == AutoCaptureMode.ExceptStream) && !platform_.Locked)
        {
            SetCapture(true, automatic: true);
        }
        else if (closed && autoCaptured_ && keys_.Capturing)
        {
            SetCapture(false, automatic: true);
        }
        shell_.Update();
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
        shell_.Update();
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
        shell_.Notify(title, detail, 10000, warning);
        // The PC's notifications aren't seen in the headset. A low battery
        // the Frame tells there itself (SendBatteryWarnings).
        if (alert == BatteryAlert.WeakCharger && settings_.VrBanner && keys_.Capturing)
        {
            var picture = VrBanner.Render(title, detail, BannerKind.Warning);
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
        var low = VrBanner.Render(Ui.T("battery.vr", battery_.LowPercent), Ui.T("battery.low.detail"), BannerKind.Warning);
        link_.Send(Protocol.BatteryBannerFrame(1, low));
        var veryLow = VrBanner.Render(Ui.T("battery.vr", battery_.VeryLowPercent), Ui.T("battery.very_low.detail"), BannerKind.Warning);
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
        var wentOff = !worn && lastWorn_ == true;
        lastWorn_ = worn;
        if (settings_.SoundFollowsHeadset)
        {
            if (wentOff)
            {
                sound_?.HeadsetWentOff();
            }
            else if (worn)
            {
                sound_?.HeadsetWentOn();
            }
        }
        battery_.OnHeadset(worn, DateTime.UtcNow);
        lostAt_ = DateTime.MaxValue;
        headsetOff_ = !worn;
        Log.Write((worn ? "headset on" : "headset off") + (controllers ? ", controllers on" : ", controllers off"));
        if (wentOn && !keys_.Capturing &&
            (settings_.HeadsetCapture == HeadsetCaptureMode.Always ||
             (settings_.HeadsetCapture == HeadsetCaptureMode.ControllersOff && !controllers)) &&
            !platform_.Locked)
        {
            SetCapture(true, ifFree: true); // else as by the hotkey: the mouse too, until released
        }
        if (!worn && keys_.Capturing)
        {
            SetCapture(false);
            if (settings_.CaptureIndicator == IndicatorMode.Overlay)
            {
                shell_.Indicator.ShowMessage(Ui.T("banner.headset_off"), Ui.T("banner.headset_off.detail"), 2000, BannerKind.Released);
            }
        }
        shell_.Update();
    }

    // An agent older than the Frame package next to the helper: offer the update.
    void CheckAgentVersion()
    {
        var parts = link_.AgentInfo.Split(' '); // "framebridge-agent 0.6.0 keys=…"
        var package = FramePackage.Version;
        if (parts.Length >= 2 && parts[0] == "framebridge-agent" && Version.TryParse(parts[1], out var agent) &&
            package != null && agent < package)
        {
            OfferSetup("offer.update");
        }
    }

    public void SetSoundFollowsHeadset(bool on)
    {
        settings_.SoundFollowsHeadset = on;
        settings_.Save();
        sound_?.Forget();
        ObserveSound();
        shell_.Update();
    }

    public void SetUiLanguage(string tag)
    {
        settings_.UiLanguage = tag;
        settings_.Save();
        Ui.Load(tag);
        shell_.LanguageChanged();
        SendBatteryWarningsSoon();
        shell_.Update();
        if (keys_.Capturing)
        {
            Indicate(true);
        }
    }

    public void SetMouseCapture(bool on)
    {
        settings_.CaptureMouse = on;
        settings_.Save();
        if (keys_.Capturing)
        {
            mouse_.SetCapturing(on);
            link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
            SendCaptured();
            Indicate(true);
        }
        shell_.Update();
    }

    public void SetIndicatorMode(IndicatorMode mode)
    {
        settings_.CaptureIndicator = mode;
        settings_.Save();
        shell_.Indicator.Clear();
        if (keys_.Capturing)
        {
            Indicate(true);
        }
        shell_.Update();
    }

    // The banner while capturing, on the screen and in the headset alike. With
    // the mouse captured the tray icon can't be clicked: only the hotkey helps.
    (string Title, string Detail) CapturingText() =>
        CapturingText(settings_.CaptureHotkey, mouse_.Capturing, LayoutName());

    public static (string Title, string Detail) CapturingText(string hotkey, bool mouse, string language)
    {
        var tail = language.Length > 0 ? "  ·  " + language : "";
        return (Ui.T(mouse ? "banner.keyboard_mouse" : "banner.keyboard") + tail,
                Ui.T(mouse ? "banner.keyboard_mouse.detail" : "banner.keyboard.detail", hotkey));
    }

    void ShowCapturingBanner()
    {
        var (title, detail) = CapturingText();
        shell_.Indicator.ShowCapturing(title, detail);
    }

    // `lost`: capture ended because the Frame went away, not by request.
    void Indicate(bool capturing, bool lost = false)
    {
        SendVrBanner(capturing);
        var hotkey = settings_.CaptureHotkey;
        switch (settings_.CaptureIndicator)
        {
        case IndicatorMode.Overlay when capturing:
            ShowCapturingBanner();
            break;
        case IndicatorMode.Overlay when lost:
            shell_.Indicator.ShowMessage(Ui.T("banner.lost"), Ui.T("banner.lost.detail"), 3000, BannerKind.Warning);
            break;
        case IndicatorMode.Overlay:
            shell_.Indicator.ShowMessage(Ui.T("banner.released"), Ui.T("banner.released.detail", hotkey), 1500, BannerKind.Released);
            break;
        case IndicatorMode.Notification:
            shell_.Notify("FrameBridge",
                capturing ? Ui.T(mouse_.Capturing ? "notify.keyboard_mouse" : "notify.keyboard", hotkey)
                : lost ? Ui.T("notify.lost")
                       : Ui.T("notify.released"),
                capturing ? 3000 : 1500, warning: lost);
            break;
        }
    }

    // The banner in the headset: drawn here, shown by the agent, whatever the
    // screen banner's mode. Nobody sees it once the headset is off.
    void SendVrBanner(bool capturing)
    {
        if (!settings_.VrBanner || (!capturing && (headsetOff_ || link_.State != LinkState.Connected)))
        {
            HideVrBanner();
            return;
        }
        var (title, detail) = capturing ? CapturingText()
                                        : (Ui.T("banner.released"), Ui.T("banner.released.detail", settings_.CaptureHotkey));
        ShowVrBanner(VrBanner.Render(title, detail, capturing ? BannerKind.Capture : BannerKind.Released));
    }

    void ShowVrBanner(RgbaImage picture)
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

    KeyboardLayout? layout_; // the PC's layout the Frame types in while capturing

    string LayoutName() => settings_.SyncLayout && layout_ is { } layout ? layout.ShortName : "";

    void SendLayout()
    {
        if (!settings_.SyncLayout || layout_ is not { } layout)
        {
            return;
        }
        Log.Write("layout " + layout.Xkb);
        link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", layout.Xkb) }));
    }

    void NextLayout()
    {
        if (!keys_.Capturing || !settings_.SyncLayout)
        {
            return;
        }
        var installed = platform_.Layouts.Installed();
        if (installed.Count == 0)
        {
            return;
        }
        var at = -1;
        for (var i = 0; i < installed.Count; ++i)
        {
            if (installed[i].Id == layout_?.Id)
            {
                at = i;
                break;
            }
        }
        layout_ = installed[(at + 1) % installed.Count];
        SendLayout();
        SendVrBanner(true);
        if (settings_.CaptureIndicator == IndicatorMode.Overlay)
        {
            ShowCapturingBanner();
        }
        shell_.Update();
    }

    // `automatic`: the Frame keyboard's panel asked; such a capture takes
    // only the keyboard, as the panel can't use the mouse. `ifFree`: not when
    // another PC captures already; that takes a hotkey or a click. `taken`:
    // one has just done so.
    public void SetCapture(bool on, bool automatic = false, bool ifFree = false, bool taken = false)
    {
        if (on && link_.State != LinkState.Connected)
        {
            shell_.Notify("FrameBridge", Ui.T("notify.no_link"), 2000, warning: true);
            return;
        }
        if (on == keys_.Capturing)
        {
            return;
        }
        autoCaptured_ = on && automatic;
        if (on)
        {
            // First: what follows may be for the PC that has captured now.
            link_.Send(Protocol.SettingsFrame(new[]
            {
                new KeyValuePair<string, string>("claim", automatic || ifFree ? "if-free" : "now"),
            }));
            // The Frame starts in the language the PC is typing now.
            layout_ = platform_.Layouts.Current();
            SendLayout();
            // And with the laser, whatever the last capture ended with: the
            // system pointer may have no window to show in, and in that mode
            // the mouse has no way to open the dashboard.
            if (settings_.CaptureMouse && !automatic && !settings_.MouseInVr)
            {
                SwitchMouse(true);
            }
        }
        else if (layout_ is { } layout)
        {
            if (settings_.SyncLayout)
            {
                platform_.Layouts.Activate(layout); // and the PC goes on in the Frame's last one
            }
            // The Frame's own layout again: Full Keyboard's laser typing
            // goes through it too.
            link_.Send(Protocol.SettingsFrame(new[] { new KeyValuePair<string, string>("layout", "") }));
            layout_ = null;
        }
        keys_.SetCapturing(on);
        mouse_.SetCapturing(on && settings_.CaptureMouse && !automatic);
        link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
        SendCaptured();
        Log.Write(on ? "capture on" : "capture off");
        if (!taken)
        {
            Indicate(on);
        }
        shell_.Update();
    }

    // "capture: taken": the last PC to capture has the Frame, and that is
    // another one now. What the headset shows about it is that one's.
    void OnCaptureTaken()
    {
        if (!keys_.Capturing)
        {
            return;
        }
        SetCapture(false, taken: true);
        HideVrBanner();
        var detail = Ui.T("banner.taken.detail", settings_.CaptureHotkey);
        if (settings_.CaptureIndicator == IndicatorMode.Overlay)
        {
            shell_.Indicator.ShowMessage(Ui.T("banner.taken"), detail, 3000, BannerKind.Released);
        }
        else if (settings_.CaptureIndicator == IndicatorMode.Notification)
        {
            shell_.Notify(Ui.T("banner.taken"), detail, 3000, warning: false);
        }
    }

    // "console: away 1": the Frame shows another text console than SteamOS's,
    // which is number 1, and no key reaches SteamOS until it's switched back.
    void OnConsole(string status)
    {
        if (!int.TryParse(status.AsSpan(status.LastIndexOf(' ') + 1), out var number))
        {
            return; // back again
        }
        var title = Ui.T("console.away");
        var detail = Ui.T("console.away.detail", number);
        shell_.Notify(title, detail, 10000, warning: true);
        if (settings_.VrBanner)
        {
            ShowVrBanner(VrBanner.Render(title, detail, BannerKind.Warning));
        }
    }

    void OnCaptureLost(string reason)
    {
        if (keys_.Capturing)
        {
            SetCapture(false);
            shell_.Notify("FrameBridge", Ui.T(reason), 5000, warning: true);
        }
    }

    void OnLinkState(LinkState state)
    {
        if (state != LinkState.Connected)
        {
            if (keys_.Capturing)
            {
                Indicate(false, lost: true);
            }
            keys_.SetCapturing(false); // never swallow keys that go nowhere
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
        shell_.Update();
    }

    bool setupOffered_; // once per run: a Frame that stays so isn't asked about again

    void OfferSetup(string messageKey)
    {
        if (!setupOffered_)
        {
            setupOffered_ = true; // first: more reasons may come while it asks
            setupOffered_ = shell_.OfferSetup(messageKey);
        }
    }

    public void Dispose()
    {
        keys_.SetCapturing(false);
        mouse_.SetCapturing(false);
        link_.Send(Protocol.Frame(Protocol.ReleaseAll, ReadOnlySpan<byte>.Empty));
        mouse_.Dispose();
        keyboard_.Dispose();
        clipboardPort_.Dispose();
        link_.Dispose();
        vrHide_.Dispose();
        batteryTimer_.Dispose();
        batterySend_.Dispose();
    }
}
