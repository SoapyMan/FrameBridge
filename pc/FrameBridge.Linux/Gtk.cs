using System.Runtime.InteropServices;

namespace FrameBridge;

// The part of GTK 3 that the windows use, from the system's own library: it
// brings the desktop's look, scaling and input, on Wayland and on X11.
// Loaded when the first window opens. Only the UI thread calls it.
static class Gtk
{
    const string Library = "libgtk-3.so.0", Gdk = "libgdk-3.so.0", GObject = "libgobject-2.0.so.0", GLib = "libglib-2.0.so.0",
                 Cairo = "libcairo.so.2", Layer = "libgtk-layer-shell.so.0";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Signal(IntPtr widget, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EventSignal(IntPtr widget, IntPtr happened, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Source(IntPtr data);

    [DllImport(Library)] static extern int gtk_init_check(IntPtr noCount, IntPtr noArguments);
    [DllImport(Library)] static extern void gtk_main();
    [DllImport(Library)] static extern void gtk_main_quit();
    [DllImport(Library)] static extern uint gtk_main_level();
    [DllImport(Library)] static extern IntPtr gtk_text_view_get_buffer(IntPtr view);
    [DllImport(Library)] static extern void gtk_text_buffer_get_end_iter(IntPtr buffer, ref TextPlace place);
    [DllImport(Library)] static extern void gtk_text_buffer_insert(IntPtr buffer, ref TextPlace place, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int length);
    [DllImport(Library)] static extern int gtk_text_view_scroll_to_iter(IntPtr view, ref TextPlace place, double margin, int align, double x, double y);
    [DllImport(Library)] static extern IntPtr gtk_message_dialog_new(IntPtr parent, int flags, int type, int buttons, IntPtr noFormat);
    [DllImport(Library)] static extern void gtk_message_dialog_set_markup(IntPtr dialog, [MarshalAs(UnmanagedType.LPUTF8Str)] string markup);
    [DllImport(Library)] static extern int gtk_dialog_run(IntPtr dialog);
    [DllImport(Library)] static extern void gtk_dialog_set_default_response(IntPtr dialog, int answer);
    [DllImport(Library)] static extern void gtk_dialog_response(IntPtr dialog, int answer);
    [DllImport(Library)] static extern void gtk_window_set_default_icon_name([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Library)] static extern IntPtr gtk_css_provider_new();
    [DllImport(Library)] static extern int gtk_css_provider_load_from_data(IntPtr provider, [MarshalAs(UnmanagedType.LPUTF8Str)] string css, nint length, IntPtr noError);
    [DllImport(Library)] static extern void gtk_style_context_add_provider_for_screen(IntPtr screen, IntPtr provider, uint priority);
    [DllImport(Gdk)] static extern IntPtr gdk_screen_get_default();
    [DllImport(GLib)] static extern uint g_idle_add(Source work, IntPtr data);
    [DllImport(GLib)] static extern void g_set_prgname([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(GObject)] static extern nuint g_signal_connect_data(IntPtr widget, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, Delegate handler, IntPtr data, IntPtr noFree, int flags);

    [DllImport(Library)] public static extern IntPtr gtk_window_new(int type);
    [DllImport(Library)] public static extern void gtk_window_move(IntPtr window, int x, int y);
    [DllImport(Library)] public static extern void gtk_widget_hide(IntPtr widget);
    [DllImport(Library)] public static extern void gtk_style_context_remove_class(IntPtr style, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Gdk)] public static extern void gdk_window_raise(IntPtr window);
    [DllImport(Library)] public static extern void gtk_window_set_title(IntPtr window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Library)] public static extern void gtk_window_set_resizable(IntPtr window, int on);
    [DllImport(Library)] public static extern void gtk_window_set_position(IntPtr window, int position);
    [DllImport(Library)] public static extern void gtk_window_present(IntPtr window);
    [DllImport(Library)] public static extern void gtk_window_set_focus(IntPtr window, IntPtr widget);
    [DllImport(Library)] public static extern void gtk_widget_show_all(IntPtr widget);
    [DllImport(Library)] public static extern void gtk_widget_destroy(IntPtr widget);
    [DllImport(Library)] public static extern void gtk_widget_set_sensitive(IntPtr widget, int on);
    [DllImport(Library)] public static extern void gtk_widget_set_halign(IntPtr widget, int align);
    [DllImport(Library)] public static extern void gtk_widget_set_hexpand(IntPtr widget, int on);
    [DllImport(Library)] public static extern void gtk_widget_set_size_request(IntPtr widget, int width, int height);
    [DllImport(Library)] public static extern IntPtr gtk_widget_get_window(IntPtr widget);
    [DllImport(Library)] public static extern void gtk_container_add(IntPtr container, IntPtr widget);
    [DllImport(Library)] public static extern void gtk_container_set_border_width(IntPtr container, uint width);
    [DllImport(Library)] public static extern IntPtr gtk_box_new(int orientation, int spacing);
    [DllImport(Library)] public static extern IntPtr gtk_frame_new(IntPtr noTitle);
    [DllImport(Library)] public static extern void gtk_frame_set_label_widget(IntPtr frame, IntPtr label);
    [DllImport(Library)] public static extern void gtk_frame_set_label_align(IntPtr frame, float x, float y);
    [DllImport(Library)] public static extern void gtk_widget_set_margin_start(IntPtr widget, int pixels);
    [DllImport(Library)] public static extern void gtk_widget_set_margin_end(IntPtr widget, int pixels);
    [DllImport(Library)] public static extern IntPtr gtk_grid_new();
    [DllImport(Library)] public static extern void gtk_grid_set_row_spacing(IntPtr grid, uint spacing);
    [DllImport(Library)] public static extern void gtk_grid_set_column_spacing(IntPtr grid, uint spacing);
    [DllImport(Library)] public static extern void gtk_grid_attach(IntPtr grid, IntPtr child, int left, int top, int width, int height);
    [DllImport(Library)] public static extern IntPtr gtk_label_new([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern void gtk_label_set_text(IntPtr label, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern void gtk_label_set_width_chars(IntPtr label, int characters);
    [DllImport(Library)] public static extern void gtk_label_set_xalign(IntPtr label, float align);
    [DllImport(Library)] public static extern void gtk_widget_set_valign(IntPtr widget, int align);
    [DllImport(Library)] public static extern void gtk_widget_set_visible(IntPtr widget, int on);
    [DllImport(Library)] public static extern IntPtr gtk_widget_get_style_context(IntPtr widget);
    [DllImport(Library)] public static extern void gtk_style_context_add_class(IntPtr style, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Library)] public static extern void gtk_label_set_markup(IntPtr label, [MarshalAs(UnmanagedType.LPUTF8Str)] string markup);
    [DllImport(Library)] public static extern void gtk_label_set_line_wrap(IntPtr label, int on);
    [DllImport(Library)] public static extern void gtk_label_set_max_width_chars(IntPtr label, int characters);
    [DllImport(Library)] public static extern IntPtr gtk_entry_new();
    [DllImport(Library)] public static extern void gtk_entry_set_text(IntPtr entry, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern IntPtr gtk_entry_get_text(IntPtr entry);
    [DllImport(Library)] public static extern void gtk_entry_set_width_chars(IntPtr entry, int characters);
    [DllImport(Library)] public static extern IntPtr gtk_expander_new([MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Library)] public static extern IntPtr gtk_scrolled_window_new(IntPtr noHorizontal, IntPtr noVertical);
    [DllImport(Library)] public static extern void gtk_scrolled_window_set_shadow_type(IntPtr window, int type);
    [DllImport(Library)] public static extern IntPtr gtk_text_view_new();
    [DllImport(Library)] public static extern void gtk_text_view_set_editable(IntPtr view, int on);
    [DllImport(Library)] public static extern void gtk_text_view_set_monospace(IntPtr view, int on);
    [DllImport(Library)] public static extern void gtk_text_view_set_wrap_mode(IntPtr view, int mode);
    [DllImport(Library)] public static extern IntPtr gtk_button_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern void gtk_button_set_label(IntPtr button, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern IntPtr gtk_check_button_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern IntPtr gtk_toggle_button_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern int gtk_toggle_button_get_active(IntPtr button);
    [DllImport(Library)] public static extern void gtk_toggle_button_set_active(IntPtr button, int on);
    [DllImport(Library)] public static extern IntPtr gtk_combo_box_text_new();
    [DllImport(Library)] public static extern void gtk_combo_box_text_append_text(IntPtr box, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Library)] public static extern int gtk_combo_box_get_active(IntPtr box);
    [DllImport(Library)] public static extern void gtk_combo_box_set_active(IntPtr box, int index);
    [DllImport(Library)] public static extern IntPtr gtk_scale_new_with_range(int orientation, double from, double to, double step);
    [DllImport(Library)] public static extern void gtk_scale_set_draw_value(IntPtr scale, int on);
    [DllImport(Library)] public static extern double gtk_range_get_value(IntPtr range);
    [DllImport(Library)] public static extern void gtk_range_set_value(IntPtr range, double value);
    [DllImport(Library)] public static extern IntPtr gtk_spin_button_new_with_range(double from, double to, double step);
    [DllImport(Library)] public static extern void gtk_spin_button_set_digits(IntPtr spin, uint digits);
    [DllImport(Library)] public static extern double gtk_spin_button_get_value(IntPtr spin);
    [DllImport(Library)] public static extern void gtk_spin_button_set_value(IntPtr spin, double value);

    [DllImport(Gdk)] static extern int gdk_event_get_keycode(IntPtr happened, out ushort code);
    [DllImport(Gdk)] static extern int gdk_event_get_state(IntPtr happened, out uint state);
    [DllImport(Gdk)] static extern IntPtr gdk_window_get_display(IntPtr window);
    [DllImport(Gdk)] static extern IntPtr gdk_display_get_default_seat(IntPtr display);
    [DllImport(Gdk)] static extern int gdk_seat_grab(IntPtr seat, IntPtr window, int capabilities, int ownerEvents, IntPtr noCursor, IntPtr noEvent, IntPtr noPrepare, IntPtr noData);
    [DllImport(Gdk)] static extern void gdk_seat_ungrab(IntPtr seat);

    [DllImport(Gdk)] static extern IntPtr gdk_display_get_default();
    [DllImport(Gdk)] static extern IntPtr gdk_seat_get_pointer(IntPtr seat);
    [DllImport(Gdk)] static extern void gdk_device_get_position(IntPtr device, IntPtr noScreen, out int x, out int y);
    [DllImport(Gdk)] static extern IntPtr gdk_display_get_monitor_at_point(IntPtr display, int x, int y);
    [DllImport(Gdk)] static extern void gdk_monitor_get_workarea(IntPtr monitor, out Area area);
    [DllImport(Gdk)] static extern int gdk_screen_is_composited(IntPtr screen);
    [DllImport(Gdk)] static extern IntPtr gdk_screen_get_rgba_visual(IntPtr screen);
    [DllImport(Library)] static extern void gtk_widget_set_visual(IntPtr widget, IntPtr visual);
    [DllImport(Library)] static extern void gtk_widget_get_preferred_size(IntPtr widget, IntPtr noMinimum, out Size natural);
    [DllImport(Gdk)] static extern void gdk_window_input_shape_combine_region(IntPtr window, IntPtr region, int x, int y);
    [DllImport(GObject)] static extern IntPtr g_type_name_from_instance(IntPtr item);
    [DllImport(Cairo)] static extern IntPtr cairo_region_create();
    [DllImport(Cairo)] static extern void cairo_region_destroy(IntPtr region);

    // Windows above all others on Wayland, a library of its own.
    [DllImport(Layer)] static extern int gtk_layer_is_supported();
    [DllImport(Layer)] public static extern void gtk_layer_init_for_window(IntPtr window);
    [DllImport(Layer)] public static extern void gtk_layer_set_namespace(IntPtr window, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Layer)] public static extern void gtk_layer_set_layer(IntPtr window, int layer);
    [DllImport(Layer)] public static extern void gtk_layer_set_anchor(IntPtr window, int edge, int on);
    [DllImport(Layer)] public static extern void gtk_layer_set_margin(IntPtr window, int edge, int pixels);
    public const int LayerOverlay = 3, LayerRight = 1, LayerTop = 2, LayerBottom = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct Area
    {
        public int X, Y, Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Size
    {
        public int Width, Height;
    }

    public const int Horizontal = 0, Vertical = 1, AlignStart = 1, AlignEnd = 2;
    const int KeyboardCapability = 8;

    // Choices open as a list below their box. As a menu over it, GTK's way,
    // they are cut off on Wayland, between arrows for scrolling (KWin 6.8,
    // GTK 3.24), and in Breeze hardly differ from the window behind.
    // The banner has the colors it has on Windows, whatever the theme.
    const string Style = """
        combobox { -GtkComboBox-appears-as-list: 1; }
        window.framebridge-banner { background: none; }
        window.framebridge-banner > box { padding: 8px 16px 8px 22px; border-radius: 10px; background-color: rgba(32, 33, 36, 0.93); }
        window.framebridge-banner.plain > box { border-radius: 0; background-color: rgb(32, 33, 36); }
        window.framebridge-banner > box.capture { background-image: linear-gradient(to right, rgb(240, 130, 20) 6px, transparent 6px); }
        window.framebridge-banner > box.released { background-image: linear-gradient(to right, rgb(50, 170, 90) 6px, transparent 6px); }
        window.framebridge-banner > box.message { background-image: linear-gradient(to right, rgb(40, 120, 220) 6px, transparent 6px); }
        window.framebridge-banner label { text-shadow: none; }
        window.framebridge-banner label.title { color: white; font-size: 13pt; font-weight: 600; }
        window.framebridge-banner label.detail { color: rgb(200, 200, 205); font-size: 9.5pt; }
        """;
    const uint AboveTheme = 600; // GTK_STYLE_PROVIDER_PRIORITY_APPLICATION

    // GtkTextIter: ours to hold, GTK's to fill.
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    struct TextPlace
    {
    }

    // Handlers as GTK knows them, for as long as their window is there.
    static readonly Dictionary<IntPtr, List<Delegate>> Handlers = new();
    static readonly Source Wake = _ =>
    {
        Guarded(() => drain_?.Invoke());
        return 0; // once
    };
    static readonly Stack<IntPtr> Asking = new(); // open questions
    static Action? drain_;
    static UiLoop? loop_;

    // False where there is no screen or no GTK. From then on `loop` runs
    // within GTK's own, also with no window open: the desktop keeps talking to
    // a program that has once opened one.
    public static bool Start(UiLoop loop)
    {
        try
        {
            if (loop_ == null)
            {
                g_set_prgname("framebridge"); // the window's name for the desktop, before it opens one
                if (gtk_init_check(IntPtr.Zero, IntPtr.Zero) != 0)
                {
                    // For X11. Wayland desktops take it from framebridge.desktop.
                    gtk_window_set_default_icon_name("framebridge");
                    var style = gtk_css_provider_new();
                    gtk_css_provider_load_from_data(style, Style, -1, IntPtr.Zero);
                    gtk_style_context_add_provider_for_screen(gdk_screen_get_default(), style, AboveTheme);
                    loop_ = loop;
                    Run(loop);
                }
            }
        }
        catch (DllNotFoundException error)
        {
            Log.Write("gtk: " + error.Message);
        }
        return loop_ != null;
    }

    // Until `loop` is stopped.
    static void Run(UiLoop loop) => loop.RunWithin(() =>
    {
        if (!loop.Stopped)
        {
            gtk_main();
        }
    }, drain =>
    {
        drain_ = () =>
        {
            drain();
            if (loop.Stopped)
            {
                foreach (var question in Asking)
                {
                    gtk_dialog_response(question, Cancel);
                }
                if (gtk_main_level() > 0)
                {
                    gtk_main_quit();
                }
            }
        };
        g_idle_add(Wake, IntPtr.Zero); // from any thread
    });

    // --- windows and what is in them -------------------------------------------

    // As large as what is in it.
    public static IntPtr NewWindow(string title, int margin)
    {
        var window = gtk_window_new(0);
        gtk_window_set_title(window, title);
        gtk_window_set_resizable(window, 0);
        gtk_window_set_position(window, 1); // the screen's middle, where the desktop leaves that to us
        gtk_container_set_border_width(window, (uint)margin);
        return window;
    }

    public static IntPtr Button(IntPtr window, string text, Action click)
    {
        var button = gtk_button_new_with_label(text);
        On(window, button, "clicked", click);
        return button;
    }

    public static IntPtr Row(int gap, params IntPtr[] controls)
    {
        var row = gtk_box_new(Horizontal, gap);
        foreach (var control in controls)
        {
            gtk_container_add(row, control);
        }
        return row;
    }

    // A new line at a text view's end, brought into sight.
    public static void Append(IntPtr view, string text)
    {
        var buffer = gtk_text_view_get_buffer(view);
        var end = new TextPlace();
        gtk_text_buffer_get_end_iter(buffer, ref end);
        gtk_text_buffer_insert(buffer, ref end, text, -1);
        gtk_text_view_scroll_to_iter(view, ref end, 0, 0, 0, 0);
    }

    // --- the banner over other windows ----------------------------------------

    public static bool OnWayland => Marshal(g_type_name_from_instance(gdk_display_get_default())).Contains("Wayland");

    // False where the desktop has no layers, or the library isn't installed.
    public static bool LayersSupported()
    {
        try
        {
            return gtk_layer_is_supported() != 0;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("banner: no " + Layer + ", " + error.GetType().Name);
            return false;
        }
    }

    public static void AddClass(IntPtr widget, string name) => gtk_style_context_add_class(gtk_widget_get_style_context(widget), name);

    // Whether what the window doesn't draw can show what is behind it.
    public static bool SeeThrough(IntPtr window)
    {
        var screen = gdk_screen_get_default();
        var visual = gdk_screen_get_rgba_visual(screen);
        if (gdk_screen_is_composited(screen) == 0 || visual == IntPtr.Zero)
        {
            return false;
        }
        gtk_widget_set_visual(window, visual);
        return true;
    }

    // The mouse has nothing to touch in it. For a window that is shown: from
    // before that GTK keeps no such shape.
    public static void LetClicksThrough(IntPtr window)
    {
        var nothing = cairo_region_create();
        gdk_window_input_shape_combine_region(gtk_widget_get_window(window), nothing, 0, 0);
        cairo_region_destroy(nothing);
    }

    public static (int Width, int Height) PreferredSize(IntPtr widget)
    {
        gtk_widget_get_preferred_size(widget, IntPtr.Zero, out var size);
        return (size.Width, size.Height);
    }

    // The screen the mouse is on, without panels. For X11: Wayland tells
    // nobody where the mouse is.
    public static Area AreaAtPointer()
    {
        var display = gdk_display_get_default();
        gdk_device_get_position(gdk_seat_get_pointer(gdk_display_get_default_seat(display)), IntPtr.Zero, out var x, out var y);
        gdk_monitor_get_workarea(gdk_display_get_monitor_at_point(display, x, y), out var area);
        return area;
    }

    // For a text with markup.
    public static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // GTK's own string, which it keeps.
    public static string Marshal(IntPtr text) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8(text) ?? "";

    // --- questions, which wait for the answer; everything else goes on --------------

    const int Ok = -5, Cancel = -6, Yes = -8;

    // `parent`: zero for none.
    public static void Tell(IntPtr parent, string text) => Question(parent, text, 0, 1, Ok);
    public static bool Confirm(IntPtr parent, string text) => Question(parent, text, 0, 5, Ok) == Ok;
    public static bool Ask(IntPtr parent, string text) => Question(parent, text, 2, 4, Yes) == Yes;

    static int Question(IntPtr parent, string text, int type, int buttons, int enter)
    {
        if (loop_ is not { Stopped: false })
        {
            return Cancel; // the program is ending
        }
        const int modal = 1, goesWithParent = 2;
        var dialog = gtk_message_dialog_new(parent, modal | goesWithParent, type, buttons, IntPtr.Zero);
        gtk_message_dialog_set_markup(dialog, Escape(text));
        gtk_window_set_title(dialog, "FrameBridge");
        gtk_dialog_set_default_response(dialog, enter);
        Asking.Push(dialog);
        var answer = gtk_dialog_run(dialog);
        Asking.Pop();
        if (answer != Gone)
        {
            gtk_widget_destroy(dialog);
        }
        return answer;
    }

    const int Gone = -1; // destroyed, with its parent

    // --- signals ----------------------------------------------------------------

    // `window`: whose end lets go of the handler.
    public static void On(IntPtr window, IntPtr widget, string signal, Action handler) =>
        Connect(window, widget, signal, new Signal((_, _) => Guarded(handler)));

    // The key's evdev code and GDK's modifiers; the key goes no further.
    public static void OnKey(IntPtr window, IntPtr widget, Func<int, uint, bool> handler) =>
        Connect(window, widget, "key-press-event", new EventSignal((_, happened, _) =>
        {
            gdk_event_get_keycode(happened, out var code);
            gdk_event_get_state(happened, out var state);
            var taken = false;
            Guarded(() => taken = handler(code - 8, state)); // X's codes are evdev's and 8, on Wayland too
            return taken ? 1 : 0;
        }));

    // Esc, where nothing in the window wanted it.
    public static void OnEscape(IntPtr window, Action handler) =>
        Connect(window, window, "key-press-event", new EventSignal((_, happened, _) =>
        {
            gdk_event_get_keycode(happened, out var code);
            if (code - 8 != 1)
            {
                return 0;
            }
            Guarded(handler);
            return 1;
        }), after: true);

    // A link in a label's text.
    public static void OnLink(IntPtr window, IntPtr label, Action handler) =>
        Connect(window, label, "activate-link", new EventSignal((_, _, _) =>
        {
            Guarded(handler);
            return 1;
        }));

    public static void OnFocusOut(IntPtr window, IntPtr widget, Action handler) =>
        Connect(window, widget, "focus-out-event", new EventSignal((_, _, _) =>
        {
            Guarded(handler);
            return 0;
        }));

    static void Connect(IntPtr window, IntPtr widget, string signal, Delegate handler, bool after = false)
    {
        if (!Handlers.TryGetValue(window, out var kept))
        {
            Handlers[window] = kept = new List<Delegate>();
        }
        kept.Add(handler);
        g_signal_connect_data(widget, signal, handler, IntPtr.Zero, IntPtr.Zero, after ? 1 : 0);
    }

    // After the window's destruction, not from within a handler of its.
    public static void Forget(IntPtr window) => Handlers.Remove(window);

    // Nothing may be thrown through GTK.
    static void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            Log.Write("window: " + error);
        }
    }

    // Every key for this window, the desktop's own shortcuts included.
    public static void GrabKeys(IntPtr widget)
    {
        var window = gtk_widget_get_window(widget);
        gdk_seat_grab(gdk_display_get_default_seat(gdk_window_get_display(window)), window, KeyboardCapability, 1,
                      IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    public static void ReleaseKeys(IntPtr widget) =>
        gdk_seat_ungrab(gdk_display_get_default_seat(gdk_window_get_display(gtk_widget_get_window(widget))));
}
