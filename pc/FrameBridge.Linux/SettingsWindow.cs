using System.ComponentModel;
using System.Diagnostics;
using static FrameBridge.Gtk;
using static FrameBridge.SettingsChoices;

namespace FrameBridge;

// Every setting in one window, applied as it changes, like the one on
// Windows (pc/FrameBridge/SettingsWindow.cs).
sealed class SettingsWindow
{
    const int Gap = 6, Margin = 12;
    const uint Shift = 1, Control = 1 << 2, Alt = 1 << 3, Super = 1 << 6 | 1 << 26;

    readonly ISettingsActions actions_;
    readonly SynchronizationContext ui_;
    readonly IntPtr window_;
    readonly List<Action> show_ = new(); // puts each setting into its control
    IntPtr content_;
    bool loading_; // values are being shown, not chosen

    // After the window is gone.
    public event Action? Closed;

    public SettingsWindow(ISettingsActions actions, SynchronizationContext ui)
    {
        (actions_, ui_) = (actions, ui);
        window_ = gtk_window_new(0);
        gtk_window_set_resizable(window_, 0); // as large as what is in it
        gtk_window_set_position(window_, 1);  // the screen's middle, where the desktop leaves that to us
        gtk_container_set_border_width(window_, Margin);
        On(window_, window_, "destroy", () => ui_.Post(_ =>
        {
            actions_.PauseHotkeys(false);
            Forget(window_);
            Closed?.Invoke();
        }, null));
        Build();
    }

    public void Present() => gtk_window_present(window_);

    // Again in another interface language: every control is new.
    public void Build()
    {
        if (content_ != IntPtr.Zero)
        {
            gtk_widget_destroy(content_);
        }
        show_.Clear();
        gtk_window_set_title(window_, Ui.T("settings.title"));
        // Two columns: in one the window is taller than a laptop's screen.
        content_ = gtk_box_new(Vertical, Margin);
        var columns = gtk_box_new(Horizontal, Margin);
        var (left, right) = (gtk_box_new(Vertical, Margin), gtk_box_new(Vertical, Margin));
        gtk_container_add(columns, left);
        gtk_container_add(columns, right);
        gtk_container_add(content_, columns);

        var frame = gtk_label_new("");
        gtk_label_set_xalign(frame, 0);
        show_.Add(() => gtk_label_set_text(frame, actions_.FrameDescription));
        Section(left, "settings.group.frame", Row(frame, Button("menu.setup", actions_.OpenSetup)));
        Section(left, "settings.group.keyboard",
            ("settings.capture_hotkey", HotkeyButton(settings => settings.CaptureHotkey, actions_.SetCaptureHotkey, false)),
            ("menu.auto", Choice(AutoModes, settings => settings.AutoCapture, actions_.SetAutoCapture)),
            ("settings.headset", Choice(HeadsetModes, settings => settings.HeadsetCapture, actions_.SetHeadsetCapture)),
            ("", Check("settings.sync_layout", settings => settings.SyncLayout, actions_.SetSyncLayout)),
            ("settings.language_hotkey", List(
                LanguageHotkeys.Select(value => value == "none" ? Ui.T("menu.layout.none") : Ui.T("menu.layout.hotkey", HotkeyName(value))),
                settings => Array.IndexOf(LanguageHotkeys, settings.LanguageHotkey), at => actions_.SetLanguageHotkey(LanguageHotkeys[at]),
                settings => settings.SyncLayout)),
            ("", Check("settings.media_keys", settings => settings.KeepMediaKeysOnPc, actions_.SetKeepMediaKeys)));
        Section(left, "settings.group.screenshot",
            ("settings.screenshot", Choice(ScreenshotModes, settings => settings.Screenshot, actions_.SetScreenshot)),
            ("", Check("settings.screenshot.camera", settings => settings.ScreenshotCamera, actions_.SetScreenshotCamera,
                       settings => settings.Screenshot != ScreenshotMode.Off)));
        Section(left, "settings.group.mouse",
            ("", Check("menu.mouse", settings => settings.CaptureMouse, actions_.SetMouseCapture)),
            ("", Row(Check("menu.mouse_vr", settings => settings.MouseInVr, actions_.SetMouseInVr),
                     HotkeyButton(settings => settings.MouseVrHotkey, actions_.SetMouseVrHotkey, true))),
            ("settings.sensitivity", Sensitivity()));

        Section(right, "menu.clipboard", Row(Choice(ClipboardModes, settings => settings.Clipboard, actions_.SetClipboardMode),
                                             Button("menu.clipboard.send_now", actions_.SendClipboardNow)));
        Section(right, "menu.indicator",
            ("", Row(Choice(IndicatorModes, settings => settings.CaptureIndicator, actions_.SetIndicatorMode),
                     Choice(Positions, settings => settings.IndicatorPosition, actions_.SetIndicatorPosition,
                            settings => settings.CaptureIndicator == IndicatorMode.Overlay))),
            ("", Check("settings.vr_banner", settings => settings.VrBanner, actions_.SetVrBanner)));
        Section(right, "settings.group.battery",
            ("", Check("settings.battery.notify", settings => settings.BatteryNotify, actions_.SetBatteryNotify)),
            ("settings.battery.low", Slider(10, 50, BatteryStep, settings => settings.BatteryLowPercent, actions_.SetBatteryLowPercent,
                                            value => value + "%", settings => settings.BatteryNotify)),
            ("", Check("settings.battery.sleep", settings => settings.AutoSleep, actions_.SetAutoSleep)),
            ("settings.battery.sleep_after", Slider(5, 60, SleepStep, settings => settings.AutoSleepMinutes, actions_.SetAutoSleepMinutes,
                                                    value => Ui.T("settings.battery.minutes", value), settings => settings.AutoSleep)),
            ("", Reminder()));
        var tags = Ui.Available.Select(language => language.Tag).Prepend("").ToArray();
        var system = Ui.Available.FirstOrDefault(language => language.Tag == Ui.SystemTag).Name ?? "English";
        Section(right, "settings.group.general",
            ("menu.ui_language", List(Ui.Available.Select(language => language.Name).Prepend(Ui.T("menu.ui_language.system", system)),
                                      settings => Array.IndexOf(tags, settings.UiLanguage),
                                      // The window is built again in the new language: after this handler.
                                      at => ui_.Post(_ => actions_.SetUiLanguage(tags[at]), null))),
            ("", Row(Button("settings.open_file", () => Open(Settings.FilePath)), Button("menu.log", () => Open(Log.Path_)))));

        var close = Button("setup.close", () => gtk_widget_destroy(window_));
        gtk_widget_set_halign(close, AlignEnd);
        gtk_container_add(content_, close);
        gtk_container_add(window_, content_);
        ShowValues();
        gtk_widget_show_all(window_);
        gtk_window_set_focus(window_, close); // not a control that a stray key would change
    }

    // The settings as they are now, also after a hotkey or the tray changed one.
    public void ShowValues()
    {
        loading_ = true;
        try
        {
            foreach (var show in show_)
            {
                show();
            }
        }
        finally
        {
            loading_ = false;
        }
    }

    // --- layout ----------------------------------------------------------------

    static IntPtr Row(params IntPtr[] controls)
    {
        var row = gtk_box_new(Horizontal, Gap);
        foreach (var control in controls)
        {
            gtk_container_add(row, control);
        }
        return row;
    }

    static void Section(IntPtr column, string title, IntPtr only) => Section(column, title, ("", only));

    // A titled frame around rows: a name and its control, or a control alone.
    static void Section(IntPtr column, string title, params (string Name, IntPtr Control)[] rows)
    {
        var grid = gtk_grid_new();
        gtk_grid_set_row_spacing(grid, Gap);
        gtk_grid_set_column_spacing(grid, 2 * Gap);
        gtk_container_set_border_width(grid, Margin);
        for (var i = 0; i < rows.Length; ++i)
        {
            var (name, control) = rows[i];
            if (name.Length == 0)
            {
                gtk_grid_attach(grid, control, 0, i, 2, 1);
                continue;
            }
            var label = gtk_label_new(Ui.T(name));
            gtk_label_set_xalign(label, 0);
            gtk_grid_attach(grid, label, 0, i, 1, 1);
            gtk_widget_set_hexpand(control, 1);
            gtk_grid_attach(grid, control, 1, i, 1, 1);
        }
        var heading = gtk_label_new(Ui.T(title));
        gtk_widget_set_margin_start(heading, Gap);
        gtk_widget_set_margin_end(heading, Gap);
        var frame = gtk_frame_new(IntPtr.Zero);
        gtk_frame_set_label_widget(frame, heading);
        gtk_frame_set_label_align(frame, 0.02f, 0.5f); // clear of the corner, on the line
        gtk_container_add(frame, grid);
        gtk_container_add(column, frame);
    }

    // --- controls ----------------------------------------------------------------

    void When(IntPtr control, string signal, Action apply) => On(window_, control, signal, () =>
    {
        if (!loading_)
        {
            apply();
        }
    });

    // `enabled`: when the setting counts at all.
    void Enable(IntPtr control, Func<Settings, bool>? enabled)
    {
        if (enabled != null)
        {
            show_.Add(() => gtk_widget_set_sensitive(control, enabled(actions_.Settings) ? 1 : 0));
        }
    }

    IntPtr Button(string text, Action click)
    {
        var button = gtk_button_new_with_label(Ui.T(text));
        On(window_, button, "clicked", click);
        return button;
    }

    IntPtr Check(string text, Func<Settings, bool> get, Action<bool> set, Func<Settings, bool>? enabled = null)
    {
        var box = gtk_check_button_new_with_label(Ui.T(text));
        show_.Add(() => gtk_toggle_button_set_active(box, get(actions_.Settings) ? 1 : 0));
        When(box, "toggled", () => set(gtk_toggle_button_get_active(box) != 0));
        Enable(box, enabled);
        return box;
    }

    IntPtr Reminder()
    {
        var box = Check("settings.battery.awake", settings => settings.AwakeReminder, actions_.SetAwakeReminder);
        show_.Add(() => gtk_button_set_label(box, Ui.T("settings.battery.awake", actions_.Settings.AwakeAfterMinutes)));
        return box;
    }

    IntPtr Choice<T>((T Value, string Key)[] items, Func<Settings, T> get, Action<T> set, Func<Settings, bool>? enabled = null) =>
        List(items.Select(item => Ui.T(item.Key)),
             settings => Array.FindIndex(items, item => EqualityComparer<T>.Default.Equals(item.Value, get(settings))),
             at => set(items[at].Value), enabled);

    IntPtr List(IEnumerable<string> items, Func<Settings, int> get, Action<int> set, Func<Settings, bool>? enabled = null)
    {
        var box = gtk_combo_box_text_new();
        foreach (var item in items)
        {
            gtk_combo_box_text_append_text(box, item);
        }
        show_.Add(() => gtk_combo_box_set_active(box, Math.Max(0, get(actions_.Settings))));
        When(box, "changed", () => set(gtk_combo_box_get_active(box)));
        Enable(box, enabled);
        return box;
    }

    IntPtr Slider(int from, int to, int step, Func<Settings, int> get, Action<int> set, Func<int, string> text, Func<Settings, bool> enabled)
    {
        // Counted in steps: GTK would stop between them.
        var scale = gtk_scale_new_with_range(Horizontal, from / step, to / step, 1);
        gtk_scale_set_draw_value(scale, 0);
        gtk_widget_set_size_request(scale, 180, -1);
        var label = gtk_label_new("");
        gtk_label_set_width_chars(label, 8);
        gtk_label_set_xalign(label, 0);
        var last = 0; // dragging tells of every pixel
        show_.Add(() =>
        {
            last = Math.Clamp(get(actions_.Settings) / step, from / step, to / step);
            if ((int)Math.Round(gtk_range_get_value(scale)) != last)
            {
                gtk_range_set_value(scale, last);
            }
            gtk_label_set_text(label, text(get(actions_.Settings)));
        });
        When(scale, "value-changed", () =>
        {
            var now = (int)Math.Round(gtk_range_get_value(scale));
            if (now != last)
            {
                last = now;
                gtk_label_set_text(label, text(now * step));
                set(now * step);
            }
        });
        Enable(scale, enabled);
        return Row(scale, label);
    }

    IntPtr Sensitivity()
    {
        var spin = gtk_spin_button_new_with_range(0.1, 5, 0.1);
        gtk_spin_button_set_digits(spin, 2);
        gtk_widget_set_halign(spin, AlignStart);
        show_.Add(() =>
        {
            // Setting it again would undo what is being typed.
            if (Math.Abs(gtk_spin_button_get_value(spin) - actions_.Settings.MouseSensitivity) > 0.001)
            {
                gtk_spin_button_set_value(spin, actions_.Settings.MouseSensitivity);
            }
        });
        When(spin, "value-changed", () => actions_.SetSensitivity(Math.Round(gtk_spin_button_get_value(spin), 2)));
        return spin;
    }

    // A button that, pressed, records the next key combination, as KDE's do.
    // Esc or another click leaves it as it was; Backspace or Delete empties it
    // where that is allowed.
    IntPtr HotkeyButton(Func<Settings, string> get, Action<string> set, bool optional)
    {
        var button = gtk_toggle_button_new_with_label("");
        gtk_widget_set_halign(button, AlignStart);
        gtk_widget_set_size_request(button, 160, -1);
        var recording = false;
        void Show() => gtk_button_set_label(button, recording ? Ui.T("settings.hotkey.press")
                                                    : get(actions_.Settings) is { Length: > 0 } hotkey ? hotkey : Ui.T("settings.hotkey.none"));
        void Record(bool on)
        {
            if (recording == on)
            {
                return;
            }
            recording = on;
            gtk_toggle_button_set_active(button, on ? 1 : 0);
            actions_.PauseHotkeys(on);
            if (on)
            {
                GrabKeys(button);
            }
            else
            {
                ReleaseKeys(button);
            }
            Show();
        }
        show_.Add(Show);
        On(window_, button, "toggled", () => Record(gtk_toggle_button_get_active(button) != 0));
        OnFocusOut(window_, button, () => Record(false));
        OnKey(window_, button, (key, state) =>
        {
            if (!recording)
            {
                return false;
            }
            var modifiers = state & (Shift | Control | Alt | Super);
            var name = KeyTable.NameOf(key);
            if (name == null || Hotkey.IsModifier(KeyTable.Vk(key)))
            {
                return true; // the combination isn't finished
            }
            if (modifiers == 0)
            {
                if (optional && name is "Back" or "Delete")
                {
                    set("");
                    Record(false);
                }
                else if (name == "Escape")
                {
                    Record(false);
                }
                return true; // a key alone would take it from every application
            }
            var hotkey = string.Concat((modifiers & Control) != 0 ? "Ctrl+" : "", (modifiers & Alt) != 0 ? "Alt+" : "",
                                       (modifiers & Shift) != 0 ? "Shift+" : "", (modifiers & Super) != 0 ? "Super+" : "", name);
            // Shift with a key is typing, which framebridge-input tells nobody of.
            if (modifiers != Shift && !Hotkey.Parse(hotkey, KeyTable.ByName).SwitchesConsole)
            {
                set(hotkey);
                Record(false);
            }
            return true;
        });
        return button;
    }

    static void Open(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { path } })?.Dispose();
            }
        }
        catch (Win32Exception error)
        {
            Log.Write("xdg-open: " + error.Message);
        }
    }
}
