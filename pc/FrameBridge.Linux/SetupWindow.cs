using static FrameBridge.Gtk;

namespace FrameBridge;

// The window of FrameSetup: the address, the four steps with their states and
// the buttons, like the one on Windows (pc/FrameBridge/SetupDialog.cs).
sealed class SetupWindow : ISetupView
{
    const int Gap = 6, Margin = 12, TextWidth = 62;

    // `Mark` and `Detail`: labels.
    sealed record Step(IntPtr Mark, IntPtr Detail);

    readonly FrameSetup setup_;
    readonly SynchronizationContext ui_;
    readonly IntPtr window_, address_, user_, find_, found_, log_, start_, reinstall_, check_, close_;
    readonly Dictionary<SetupStep, Step> steps_ = new();
    readonly List<IntPtr> foundButtons_ = new();
    // GTK's are gone with the window, but the setup may still be at work.
    volatile bool closed_;
    // So what is in the fields is kept here too.
    string addressText_, userText_;

    // After the window is gone. True: the link should reconnect.
    public event Action<bool>? Closed;

    // On the UI thread, `ui`.
    public SetupWindow(Settings settings, AgentLink link, SynchronizationContext ui)
    {
        (ui_, addressText_, userText_) = (ui, settings.Host, settings.User);
        setup_ = new FrameSetup(settings, link, this);
        window_ = NewWindow(Ui.T("setup.title"), Margin);
        var content = gtk_box_new(Vertical, Margin);

        var intro = Text("");
        var how = Escape(Ui.T("setup.intro.link"));
        gtk_label_set_markup(intro, Escape(Ui.T("setup.intro")).Replace(how, $"<a href=\"help\">{how}</a>"));
        OnLink(window_, intro, () => Tell(window_, Ui.T("setup.ssh_help")));
        gtk_container_add(content, intro);

        address_ = Entry(settings.Host, 22);
        user_ = Entry(settings.User, 11);
        find_ = Button(window_, Ui.T("setup.find"), async () => await setup_.Find());
        gtk_container_add(content, Row(Gap, gtk_label_new(Ui.T("setup.address")), address_, find_,
                                       gtk_label_new(Ui.T("setup.user")), user_));
        found_ = gtk_box_new(Vertical, Gap);
        gtk_container_add(content, found_);

        var grid = gtk_grid_new();
        gtk_grid_set_row_spacing(grid, Margin);
        gtk_grid_set_column_spacing(grid, Margin);
        foreach (var (step, title) in new[]
                 {
                     (SetupStep.Ssh, "setup.step.ssh"), (SetupStep.Login, "setup.step.login"),
                     (SetupStep.Install, "setup.step.install"), (SetupStep.Connection, "setup.step.connection"),
                 })
        {
            var (mark, name, detail) = (gtk_label_new(""), Text(""), Text(""));
            gtk_label_set_width_chars(mark, 2);
            gtk_widget_set_valign(mark, AlignStart);
            gtk_label_set_markup(name, "<b>" + Escape(Ui.T(title)) + "</b>");
            gtk_style_context_add_class(gtk_widget_get_style_context(detail), "dim-label");
            var text = gtk_box_new(Vertical, 2);
            gtk_container_add(text, name);
            gtk_container_add(text, detail);
            gtk_grid_attach(grid, mark, 0, steps_.Count, 1, 1);
            gtk_grid_attach(grid, text, 1, steps_.Count, 1, 1);
            steps_[step] = new Step(mark, detail);
        }
        gtk_container_add(content, grid);

        log_ = gtk_text_view_new();
        gtk_text_view_set_editable(log_, 0);
        gtk_text_view_set_monospace(log_, 1);
        gtk_text_view_set_wrap_mode(log_, 3); // at words, or anywhere in a long one
        var scrolled = gtk_scrolled_window_new(IntPtr.Zero, IntPtr.Zero);
        gtk_scrolled_window_set_shadow_type(scrolled, 1);
        gtk_widget_set_size_request(scrolled, -1, 160);
        gtk_container_add(scrolled, log_);
        var details = gtk_expander_new(Ui.T("setup.details"));
        gtk_container_add(details, scrolled);
        gtk_container_add(content, details);

        start_ = Button(window_, Ui.T("setup.start"), async () => await setup_.SetUp());
        reinstall_ = Button(window_, Ui.T("setup.reinstall"), async () => await setup_.Reinstall());
        check_ = Button(window_, Ui.T("setup.check"), async () => await setup_.Check());
        close_ = Button(window_, Ui.T("setup.close"), () => gtk_widget_destroy(window_));
        var buttons = Row(Gap, start_, reinstall_, check_, close_);
        gtk_widget_set_halign(buttons, AlignEnd);
        gtk_container_add(content, buttons);
        foreach (var field in new[] { address_, user_ })
        {
            On(window_, field, "activate", async () => await setup_.SetUp()); // Enter
        }
        OnEscape(window_, () =>
        {
            if (!setup_.Busy)
            {
                gtk_widget_destroy(window_);
            }
        });
        On(window_, address_, "changed", () => addressText_ = Marshal(gtk_entry_get_text(address_)));
        On(window_, user_, "changed", () => userText_ = Marshal(gtk_entry_get_text(user_)));
        On(window_, window_, "destroy", () =>
        {
            closed_ = true;
            ui_.Post(_ =>
            {
                Forget(window_);
                setup_.Dispose();
                Closed?.Invoke(setup_.Changed);
            }, null);
        });

        gtk_container_add(window_, content);
        gtk_widget_show_all(window_);
        foreach (var step in steps_.Keys)
        {
            Show(step, SetupMark.Unknown, "");
        }
        gtk_window_set_focus(window_, start_);
        ((ISetupView)this).Update();
        ui_.Post(async _ => await setup_.Begin(), null);
    }

    public void Present() => gtk_window_present(window_);

    // A text that takes as many lines as it needs.
    static IntPtr Text(string text)
    {
        var label = gtk_label_new(text);
        gtk_label_set_xalign(label, 0);
        gtk_label_set_line_wrap(label, 1);
        gtk_label_set_width_chars(label, TextWidth);
        gtk_label_set_max_width_chars(label, TextWidth);
        return label;
    }

    static IntPtr Entry(string text, int characters)
    {
        var entry = gtk_entry_new();
        gtk_entry_set_text(entry, text);
        gtk_entry_set_width_chars(entry, characters);
        return entry;
    }

    // On the UI thread, and only while there is a window.
    void OnUi(Action action)
    {
        if (SynchronizationContext.Current != ui_)
        {
            ui_.Post(_ => OnUi(action), null);
        }
        else if (!closed_)
        {
            action();
        }
    }

    // --- ISetupView --------------------------------------------------------------

    public string Address
    {
        get => addressText_;
        set
        {
            addressText_ = value;
            OnUi(() => gtk_entry_set_text(address_, value));
        }
    }

    public string User
    {
        get => userText_;
        set
        {
            userText_ = value;
            OnUi(() => gtk_entry_set_text(user_, value));
        }
    }

    public void FocusAddress() => OnUi(() => gtk_window_set_focus(window_, address_));

    public void Show(SetupStep step, SetupMark mark, string detail) => OnUi(() =>
    {
        var (sign, color) = mark switch
        {
            SetupMark.Ok => ("✓", "#1e8c3c"),
            SetupMark.Warn => ("!", "#dc8200"),
            SetupMark.Bad => ("✗", "#c82828"),
            SetupMark.Busy => ("…", "#808080"),
            _ => ("•", "#808080"),
        };
        gtk_label_set_markup(steps_[step].Mark, $"<span foreground=\"{color}\" weight=\"bold\" size=\"large\">{sign}</span>");
        gtk_label_set_text(steps_[step].Detail, detail);
        gtk_widget_set_visible(steps_[step].Detail, detail.Length > 0 ? 1 : 0);
    });

    public void Say(string line) => OnUi(() => Append(log_, line + "\n"));

    void ISetupView.Update() => OnUi(() =>
    {
        foreach (var control in new[] { start_, check_, address_, user_, find_, found_, close_ })
        {
            gtk_widget_set_sensitive(control, setup_.Busy ? 0 : 1);
        }
        gtk_widget_set_sensitive(reinstall_, setup_.CanReinstall ? 1 : 0);
    });

    public bool Confirm(string text) => !closed_ && Gtk.Confirm(window_, text);
    public bool Ask(string text) => !closed_ && Gtk.Ask(window_, text);

    // A button for each below the address, until one is pressed.
    public void Choose(IReadOnlyList<FrameDiscovery.Found> frames, Func<FrameDiscovery.Found, Task> use) => OnUi(() =>
    {
        void Clear()
        {
            foreach (var button in foundButtons_)
            {
                gtk_widget_destroy(button);
            }
            foundButtons_.Clear();
        }
        Clear();
        foreach (var frame in frames)
        {
            var button = Button(window_, $"{frame.Name} ({frame.Address})", () => ui_.Post(async _ =>
            {
                OnUi(Clear); // not from within the button's own handler
                await use(frame);
            }, null));
            foundButtons_.Add(button);
            gtk_container_add(found_, button);
        }
        gtk_widget_show_all(found_);
    });

    // The distribution's package manager does that; the step's text says so.
    public void OfferSshInstall(bool offered) { }
    public Task InstallSshAsync() => Task.CompletedTask;

    public async Task RunInConsoleAsync(string program, IEnumerable<string> arguments)
    {
        if (!await Terminal.RunAsync(program, arguments, () => closed_))
        {
            OnUi(() => Tell(window_, Ui.T("setup.no_terminal")));
        }
    }
}
