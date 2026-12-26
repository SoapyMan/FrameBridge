using System.Runtime.InteropServices;

namespace FrameBridge;

// The part of GTK 3 that the windows use, from the system's own library: it
// brings the desktop's look, scaling and input, on Wayland and on X11.
// Loaded when the first window opens. Only the UI thread calls it.
static class Gtk
{
    const string Library = "libgtk-3.so.0", Gdk = "libgdk-3.so.0", GObject = "libgobject-2.0.so.0", GLib = "libglib-2.0.so.0";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Signal(IntPtr widget, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EventSignal(IntPtr widget, IntPtr happened, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Source(IntPtr data);

    [DllImport(Library)] static extern int gtk_init_check(IntPtr noCount, IntPtr noArguments);
    [DllImport(Library)] static extern void gtk_main();
    [DllImport(Library)] static extern void gtk_main_quit();
    [DllImport(Library)] static extern IntPtr gtk_css_provider_new();
    [DllImport(Library)] static extern int gtk_css_provider_load_from_data(IntPtr provider, [MarshalAs(UnmanagedType.LPUTF8Str)] string css, nint length, IntPtr noError);
    [DllImport(Library)] static extern void gtk_style_context_add_provider_for_screen(IntPtr screen, IntPtr provider, uint priority);
    [DllImport(Gdk)] static extern IntPtr gdk_screen_get_default();
    [DllImport(GLib)] static extern uint g_idle_add(Source work, IntPtr data);
    [DllImport(GLib)] static extern void g_set_prgname([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(GObject)] static extern nuint g_signal_connect_data(IntPtr widget, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, Delegate handler, IntPtr data, IntPtr noFree, int flags);

    [DllImport(Library)] public static extern IntPtr gtk_window_new(int type);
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

    public const int Horizontal = 0, Vertical = 1, AlignStart = 1, AlignEnd = 2;
    const int KeyboardCapability = 8;

    // Choices open as a list below their box. As a menu over it, GTK's way,
    // they are cut off on Wayland, between arrows for scrolling (KWin 6.8,
    // GTK 3.24), and in Breeze hardly differ from the window behind.
    const string Style = "combobox { -GtkComboBox-appears-as-list: 1; }";
    const uint AboveTheme = 600; // GTK_STYLE_PROVIDER_PRIORITY_APPLICATION

    // Handlers as GTK knows them, for as long as their window is there.
    static readonly Dictionary<IntPtr, List<Delegate>> Handlers = new();
    static readonly Source Wake = _ =>
    {
        Guarded(() => drain_?.Invoke());
        return 0; // once
    };
    static Action? drain_;
    static bool ready_;

    // False where there is no screen or no GTK. From then on `loop` runs
    // within GTK's own, also with no window open: the desktop keeps talking to
    // a program that has once opened one.
    public static bool Start(UiLoop loop)
    {
        try
        {
            if (!ready_)
            {
                g_set_prgname("framebridge"); // the window's name for the desktop, before it opens one
                ready_ = gtk_init_check(IntPtr.Zero, IntPtr.Zero) != 0;
                if (ready_)
                {
                    var style = gtk_css_provider_new();
                    gtk_css_provider_load_from_data(style, Style, -1, IntPtr.Zero);
                    gtk_style_context_add_provider_for_screen(gdk_screen_get_default(), style, AboveTheme);
                    loop.Post(_ => Run(loop), null);
                }
            }
        }
        catch (DllNotFoundException error)
        {
            Log.Write("gtk: " + error.Message);
        }
        return ready_;
    }

    // Until `loop` is stopped.
    static void Run(UiLoop loop) => loop.RunWithin(gtk_main, drain =>
    {
        drain_ = () =>
        {
            drain();
            if (loop.Stopped)
            {
                gtk_main_quit();
            }
        };
        g_idle_add(Wake, IntPtr.Zero); // from any thread
    });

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

    public static void OnFocusOut(IntPtr window, IntPtr widget, Action handler) =>
        Connect(window, widget, "focus-out-event", new EventSignal((_, _, _) =>
        {
            Guarded(handler);
            return 0;
        }));

    static void Connect(IntPtr window, IntPtr widget, string signal, Delegate handler)
    {
        if (!Handlers.TryGetValue(window, out var kept))
        {
            Handlers[window] = kept = new List<Delegate>();
        }
        kept.Add(handler);
        g_signal_connect_data(widget, signal, handler, IntPtr.Zero, IntPtr.Zero, 0);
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
