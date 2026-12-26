namespace FrameBridge;

// What the tray icon shows now.
sealed record TrayState(Rgb Shell, int Percent, Rgb PercentColor, string Tip, IReadOnlyList<TrayItem> Menu);

// A line of its menu. `Checked`: null for one that can't be. A separator has
// no label.
sealed record TrayItem(string Label, Action? Click = null, bool Enabled = true, bool? Checked = null, string Hotkey = "");

// The icon in the desktop's tray and its menu, as KDE and most others take
// them over D-Bus: a StatusNotifierItem, which the desktop draws, and a
// com.canonical.dbusmenu, which it shows. GNOME needs its AppIndicator
// extension for both. The menu keeps its lines; only what they say changes.
sealed class Tray
{
    const string ItemPath = "/StatusNotifierItem", ItemApi = "org.kde.StatusNotifierItem",
                 MenuPath = "/MenuBar", MenuApi = "com.canonical.dbusmenu",
                 PropertiesApi = "org.freedesktop.DBus.Properties",
                 Watcher = "org.kde.StatusNotifierWatcher", WatcherPath = "/StatusNotifierWatcher",
                 Pictures = "a(iiay)", MenuLine = "(ia{sv}av)";
    // Desktops scale the nearest one to their panel.
    static readonly int[] Sizes = { 16, 22, 24, 32, 44, 48, 64 };

    readonly SessionBus bus_;
    readonly SynchronizationContext ui_;
    readonly Action opening_;
    readonly object gate_ = new();
    readonly Dictionary<(Rgb, int, Rgb), object[]> drawn_ = new();
    TrayState state_;

    // `opening` is called on the UI thread when the menu is about to show.
    public Tray(SessionBus bus, SynchronizationContext ui, TrayState state, Action opening)
    {
        (bus_, ui_, state_, opening_) = (bus, ui, state, opening);
        bus_.AddObject(ItemPath, AnswerItem);
        bus_.AddObject(MenuPath, AnswerMenu);
        // Now, and again whenever the desktop's tray starts anew.
        bus_.Watch($"type='signal',sender='org.freedesktop.DBus',member='NameOwnerChanged',arg0='{Watcher}'", names =>
        {
            names.Skip("ss");
            if (names.String().Length > 0)
            {
                Register();
            }
        });
    }

    // Once the bus runs.
    public void Register() => bus_.Call(Watcher, WatcherPath, Watcher, "RegisterStatusNotifierItem", "s", bus_.Name);

    public void Show(TrayState state)
    {
        TrayState before;
        lock (gate_)
        {
            (before, state_) = (state_, state);
        }
        if ((before.Shell, before.Percent, before.PercentColor) != (state.Shell, state.Percent, state.PercentColor))
        {
            bus_.Signal(ItemPath, ItemApi, "NewIcon");
        }
        if (before.Tip != state.Tip)
        {
            bus_.Signal(ItemPath, ItemApi, "NewToolTip");
        }
        // Clicks don't show, and a new delegate each time would look like a change.
        var changed = Enumerable.Range(0, state.Menu.Count)
            .Where(i => state.Menu[i] with { Click = null } != before.Menu[i] with { Click = null })
            .Select(i => new object[] { i + 1, Describe(state.Menu[i]) }).ToArray();
        if (changed.Length > 0)
        {
            bus_.Signal(MenuPath, MenuApi, "ItemsPropertiesUpdated", "a(ia{sv})a(ias)", changed, Array.Empty<object>());
        }
    }

    TrayState State()
    {
        lock (gate_)
        {
            return state_;
        }
    }

    // --- the icon ----------------------------------------------------------------

    (string, object[])? AnswerItem(string api, string member, SessionBus.Reader arguments) => (api, member) switch
    {
        (PropertiesApi, "Get" or "GetAll") => Properties(ItemProperties(), member, arguments),
        // The menu opens for either button by itself, see ItemIsMenu.
        (ItemApi, "Activate" or "SecondaryActivate" or "ContextMenu" or "Scroll") => ("", Array.Empty<object>()),
        _ => null,
    };

    Dictionary<string, Variant> ItemProperties()
    {
        var state = State();
        return new()
        {
            ["Category"] = new("s", "ApplicationStatus"),
            ["Id"] = new("s", "framebridge"),
            ["Title"] = new("s", "FrameBridge"),
            ["Status"] = new("s", "Active"),
            ["WindowId"] = new("i", 0),
            ["IconName"] = new("s", ""),
            ["IconPixmap"] = new(Pictures, Draw(state)),
            ["OverlayIconName"] = new("s", ""),
            ["OverlayIconPixmap"] = new(Pictures, Array.Empty<object>()),
            ["AttentionIconName"] = new("s", ""),
            ["AttentionIconPixmap"] = new(Pictures, Array.Empty<object>()),
            ["AttentionMovieName"] = new("s", ""),
            ["ToolTip"] = new($"(s{Pictures}ss)", new object[] { "", Array.Empty<object>(), state.Tip, "" }),
            ["ItemIsMenu"] = new("b", true),
            ["Menu"] = new("o", MenuPath),
        };
    }

    // Called on the bus's thread alone. There are only so many looks.
    object[] Draw(TrayState state)
    {
        var look = (state.Shell, state.Percent, state.PercentColor);
        if (!drawn_.TryGetValue(look, out var pictures))
        {
            pictures = Sizes.Select(size => (object)new object[]
            {
                size, size, Argb(HeadsetIcon.Render(state.Shell, state.Percent, state.PercentColor, size).Pixels),
            }).ToArray();
            drawn_[look] = pictures;
        }
        return pictures;
    }

    // RGBA to ARGB, both byte by byte.
    static byte[] Argb(byte[] rgba)
    {
        var argb = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            (argb[i], argb[i + 1], argb[i + 2], argb[i + 3]) = (rgba[i + 3], rgba[i], rgba[i + 1], rgba[i + 2]);
        }
        return argb;
    }

    // --- the menu ------------------------------------------------------------------

    (string, object[])? AnswerMenu(string api, string member, SessionBus.Reader arguments)
    {
        if (api == PropertiesApi && member is "Get" or "GetAll")
        {
            return Properties(new()
            {
                ["Version"] = new("u", 3),
                ["TextDirection"] = new("s", "ltr"),
                ["Status"] = new("s", "normal"),
                ["IconThemePath"] = new("as", Array.Empty<object>()),
            }, member, arguments);
        }
        if (api != MenuApi)
        {
            return null;
        }
        var menu = State().Menu;
        switch (member)
        {
        case "GetLayout": // of a line, and how deep; which properties, we tell all
            return ("u" + MenuLine, new object[] { 1, Layout(menu, arguments.Int(), arguments.Int()) });
        case "GetGroupProperties":
            var ids = arguments.Array("i", one => one.Int());
            return ("a(ia{sv})", new object[]
            {
                (ids.Count > 0 ? ids : Enumerable.Range(0, menu.Count + 1)).Where(id => id >= 0 && id <= menu.Count)
                    .Select(id => new object[] { id, Describe(menu, id) }).ToArray(),
            });
        case "GetProperty":
            var line = Describe(menu, arguments.Int());
            var name = arguments.String();
            return ("v", new object[] { line.Single(one => (string)one[0] == name)[1] });
        case "Event":
            Click(menu, arguments.Int(), arguments.String());
            return ("", Array.Empty<object>());
        case "EventGroup":
            foreach (var (id, what) in arguments.Array("(isvu)", one =>
                     {
                         var clicked = (one.Int(), one.String());
                         one.Skip("vu");
                         return clicked;
                     }))
            {
                Click(menu, id, what);
            }
            return ("ai", new object[] { Array.Empty<int>() }); // the ids we don't know
        case "AboutToShow":
            ui_.Post(_ => opening_(), null);
            return ("b", new object[] { false }); // what changes is told by a signal
        case "AboutToShowGroup":
            ui_.Post(_ => opening_(), null);
            return ("aiai", new object[] { Array.Empty<int>(), Array.Empty<int>() });
        default:
            return null;
        }
    }

    void Click(IReadOnlyList<TrayItem> menu, int id, string what)
    {
        if (what == "clicked" && id > 0 && id <= menu.Count && menu[id - 1] is { Enabled: true, Click: { } click })
        {
            ui_.Post(_ => click(), null);
        }
    }

    // Line 0 holds the others, numbered from 1.
    static object[] Layout(IReadOnlyList<TrayItem> menu, int id, int depth)
    {
        var lines = id == 0 && depth != 0
            ? Enumerable.Range(1, menu.Count).Select(one => new Variant(MenuLine, Layout(menu, one, 0))).ToArray()
            : Array.Empty<Variant>();
        return new object[] { id, Describe(menu, id), lines };
    }

    static object[][] Describe(IReadOnlyList<TrayItem> menu, int id) =>
        id == 0 ? new[] { new object[] { "children-display", new Variant("s", "submenu") } } : Describe(menu[id - 1]);

    static object[][] Describe(TrayItem item)
    {
        var line = new List<object[]>();
        void Add(string name, string type, object value) => line.Add(new object[] { name, new Variant(type, value) });
        if (item.Label.Length == 0)
        {
            Add("type", "s", "separator");
            return line.ToArray();
        }
        Add("label", "s", item.Label.Replace("_", "__")); // one underlines the next letter
        Add("enabled", "b", item.Enabled);
        if (item.Checked is { } on)
        {
            Add("toggle-type", "s", "checkmark");
            Add("toggle-state", "i", on ? 1 : 0);
        }
        if (item.Hotkey.Length > 0)
        {
            Add("shortcut", "aas", new object[] { Shortcut(item.Hotkey) });
        }
        return line.ToArray();
    }

    // "Ctrl+Super+F" as the menu protocol names the keys.
    internal static string[] Shortcut(string hotkey) =>
        hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(key => key.ToLowerInvariant() switch
            {
                "ctrl" or "control" => "Control",
                "win" or "super" or "meta" => "Super",
                "alt" => "Alt",
                "shift" => "Shift",
                _ => key,
            }).ToArray();

    static (string, object[])? Properties(Dictionary<string, Variant> all, string member, SessionBus.Reader arguments)
    {
        arguments.Skip("s"); // the interface: each object has one of its own
        return member == "Get" ? ("v", new object[] { all[arguments.String()] })
                               : ("a{sv}", new object[] { all.Select(one => new object[] { one.Key, one.Value }).ToArray() });
    }
}
