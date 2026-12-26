using static FrameBridge.Gtk;

namespace FrameBridge;

// The banner on the screen, as CaptureIndicator is on Windows: shown for as
// long as the Frame holds the keyboard. It never takes the focus, and clicks
// pass through it. On Wayland only a "layer" may lie above other windows, which
// KDE, Sway and others know and GNOME doesn't: there, and without GTK, its text
// is sent as a notification.
sealed class CaptureBanner : IIndicator
{
    const int Margin = 24;

    sealed record Text(string Title, string Detail, BannerKind Kind, int Milliseconds); // 0: until the next one

    readonly UiLoop ui_;
    readonly Action<Text> notify_;
    readonly UiTimer raise_;
    IndicatorPosition position_ = IndicatorPosition.TopCenter;
    UiTimer? hide_;
    Text? wanted_;
    bool applying_, failed_;
    IntPtr window_, box_, title_, detail_;
    string color_ = "";
    bool layer_;

    public CaptureBanner(UiLoop ui, Action<string, string, int, bool> notify)
    {
        ui_ = ui;
        notify_ = text => notify(text.Title, text.Detail, text.Milliseconds > 0 ? text.Milliseconds : 3000, text.Kind == BannerKind.Warning);
        // On X11 other windows that stay on top can cover it.
        raise_ = new UiTimer(ui, TimeSpan.FromSeconds(2), () => gdk_window_raise(gtk_widget_get_window(window_)));
    }

    public IndicatorPosition Position
    {
        get => position_;
        set => position_ = value; // the Bridge shows the banner again
    }

    public void ShowCapturing(string title, string detail) => Want(new Text(title, detail, BannerKind.Capture, 0));
    public void ShowMessage(string title, string detail, int milliseconds, BannerKind kind) => Want(new Text(title, detail, kind, milliseconds));
    public void Clear() => Want(null);

    // Shown after the work at hand: that asks for the capture, which shouldn't
    // wait for the first window. Of several texts in one go the last counts.
    void Want(Text? text)
    {
        wanted_ = text;
        if (!applying_)
        {
            applying_ = true;
            ui_.Post(_ =>
            {
                applying_ = false;
                Apply();
            }, null);
        }
    }

    void Apply()
    {
        hide_?.Dispose();
        hide_ = null;
        if (wanted_ is not { } text)
        {
            Hide();
            return;
        }
        if (window_ == IntPtr.Zero && !failed_)
        {
            failed_ = !Gtk.Start(ui_) || !Create();
            if (failed_)
            {
                Log.Write("banner: this desktop shows none, notifications instead");
            }
        }
        if (failed_)
        {
            notify_(text);
            return;
        }
        Show(text);
        if (text.Milliseconds > 0)
        {
            hide_ = new UiTimer(ui_, TimeSpan.FromMilliseconds(text.Milliseconds), Clear);
            hide_.Start();
        }
    }

    bool Create()
    {
        layer_ = OnWayland;
        if (layer_ && !LayersSupported())
        {
            return false;
        }
        window_ = gtk_window_new(layer_ ? 0 : 1); // on X11 one that the window manager leaves alone
        gtk_window_set_title(window_, "FrameBridge");
        gtk_window_set_resizable(window_, 0);
        AddClass(window_, "framebridge-banner");
        if (!SeeThrough(window_))
        {
            AddClass(window_, "plain");
        }
        if (layer_)
        {
            gtk_layer_init_for_window(window_);
            gtk_layer_set_namespace(window_, "framebridge");
            gtk_layer_set_layer(window_, LayerOverlay);
        }
        box_ = gtk_box_new(Vertical, 2);
        title_ = gtk_label_new("");
        detail_ = gtk_label_new("");
        AddClass(title_, "title");
        AddClass(detail_, "detail");
        foreach (var label in new[] { title_, detail_ })
        {
            gtk_label_set_xalign(label, 0);
            gtk_container_add(box_, label);
        }
        gtk_container_add(window_, box_);
        return true;
    }

    void Show(Text text)
    {
        gtk_label_set_text(title_, text.Title);
        gtk_label_set_text(detail_, text.Detail);
        var style = gtk_widget_get_style_context(box_);
        if (color_.Length > 0)
        {
            gtk_style_context_remove_class(style, color_);
        }
        color_ = text.Kind switch { BannerKind.Released => "released", BannerKind.Message => "message", _ => "capture" };
        gtk_style_context_add_class(style, color_);
        var right = position_ is IndicatorPosition.TopRight or IndicatorPosition.BottomRight;
        var bottom = position_ is IndicatorPosition.BottomCenter or IndicatorPosition.BottomRight;
        if (layer_)
        {
            // Held by no side edge, it is in the middle. The desktop picks the
            // screen, each time the banner appears: the one in use.
            foreach (var (edge, on) in new[] { (LayerRight, right), (LayerTop, !bottom), (LayerBottom, bottom) })
            {
                gtk_layer_set_anchor(window_, edge, on ? 1 : 0);
                gtk_layer_set_margin(window_, edge, on ? Margin : 0);
            }
            gtk_widget_show_all(window_);
            LetClicksThrough(window_);
            return;
        }
        gtk_widget_show_all(box_);
        var (width, height) = PreferredSize(window_);
        var area = AreaAtPointer();
        gtk_window_move(window_, right ? area.X + area.Width - width - Margin : area.X + (area.Width - width) / 2,
                        bottom ? area.Y + area.Height - height - Margin : area.Y + Margin);
        gtk_widget_show_all(window_);
        LetClicksThrough(window_);
        gdk_window_raise(gtk_widget_get_window(window_));
        raise_.Start();
    }

    void Hide()
    {
        raise_.Stop();
        if (window_ != IntPtr.Zero)
        {
            gtk_widget_hide(window_);
        }
    }

    // `--indicator-preview`: the banner as while capturing, then as after it,
    // or the notifications in their place.
    public static int Preview(Settings settings)
    {
        var loop = new UiLoop();
        using var bus = SessionBus.Open();
        void Notify(string title, string text, int milliseconds, bool warning) =>
            ConsoleShell.SendNotification(bus, title, text, milliseconds, warning);
        var banner = new CaptureBanner(loop, Notify) { Position = settings.IndicatorPosition };
        var hotkey = settings.CaptureHotkey;
        var notifications = settings.CaptureIndicator == IndicatorMode.Notification;
        if (notifications)
        {
            Notify("FrameBridge", Ui.T(settings.CaptureMouse ? "notify.keyboard_mouse" : "notify.keyboard", hotkey), 3000, false);
        }
        else
        {
            var (title, detail) = Bridge.CapturingText(hotkey, settings.CaptureMouse, "RU");
            banner.ShowCapturing(title, detail);
        }
        using var released = new UiTimer(loop, TimeSpan.FromSeconds(4), () =>
        {
            if (notifications)
            {
                Notify("FrameBridge", Ui.T("notify.released"), 1500, false);
            }
            else
            {
                banner.ShowMessage(Ui.T("banner.released"), Ui.T("banner.released.detail", hotkey), 1500, BannerKind.Released);
            }
        });
        using var end = new UiTimer(loop, TimeSpan.FromSeconds(7), loop.Stop);
        released.Start();
        end.Start();
        loop.Run();
        return 0;
    }
}
