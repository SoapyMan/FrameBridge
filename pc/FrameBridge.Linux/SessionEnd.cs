using System.Net.Sockets;

namespace FrameBridge;

// Tells when the user signs out of the desktop. Nothing else would end a
// program without a window, and one that had a window is cut off by GTK as
// soon as the screen goes, with nothing put in order.
static class SessionEnd
{
    const string Systemd = "org.freedesktop.systemd1";
    const string SessionPath = "/org/freedesktop/systemd1/unit/graphical_2dsession_2etarget";
    static readonly TimeSpan Retry = TimeSpan.FromSeconds(1);

    // `ended` is called once, on any thread. Started outside a desktop, the
    // program has no session to end with.
    public static void Watch(SessionBus? bus, Action ended)
    {
        if (DisplaySocket(Environment.GetEnvironmentVariable) is not { } display)
        {
            return;
        }
        var told = 0; // systemd repeats itself
        void End(string how)
        {
            if (Interlocked.Exchange(ref told, 1) == 0)
            {
                Log.Write("the desktop session ended: " + how);
                ended();
            }
        }
        // First to tell, while the screen is still there: the target that
        // KDE, GNOME and others stop at the start of signing out.
        bus?.Watch($"type='signal',sender='{Systemd}',path='{SessionPath}',member='PropertiesChanged'", change =>
        {
            if (Stopped(change))
            {
                End("systemd");
            }
        });
        bus?.Call(Systemd, "/org/freedesktop/systemd1", Systemd + ".Manager", "Subscribe", "");
        // For desktops without it.
        _ = Task.Run(async () =>
        {
            await UntilGoneAsync(display, Retry);
            End("the display is gone");
        });
    }

    static bool Stopped(SessionBus.Reader change)
    {
        if (change.String() != Systemd + ".Unit")
        {
            return false;
        }
        var stopped = false;
        change.Array("{sv}", property =>
        {
            if (property.String() == "ActiveState")
            {
                stopped = property.StringVariant() == "inactive";
            }
            else
            {
                property.Skip("v");
            }
            return 0;
        });
        return stopped;
    }

    // Null when there is none on this computer.
    internal static string? DisplaySocket(Func<string, string?> variable)
    {
        if (variable("WAYLAND_DISPLAY") is { Length: > 0 } wayland)
        {
            return Path.Combine(variable("XDG_RUNTIME_DIR") ?? "/", wayland); // it may be a full path itself
        }
        return variable("DISPLAY") is { Length: > 1 } x && x[0] == ':' ? "/tmp/.X11-unix/X" + x[1..].Split('.')[0] : null;
    }

    // A silent connection. X servers close one after a while, and a compositor
    // that crashed comes back, so only a display that takes no new one is gone.
    internal static async Task UntilGoneAsync(string path, TimeSpan retry)
    {
        for (var failed = 0; failed < 3;)
        {
            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(path));
                failed = 0;
                await socket.ReceiveAsync(new byte[1], SocketFlags.None);
            }
            catch (SocketException)
            {
                ++failed;
            }
            await Task.Delay(retry);
        }
    }
}
