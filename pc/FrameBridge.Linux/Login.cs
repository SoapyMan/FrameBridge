using System.Runtime.InteropServices;

namespace FrameBridge;

// What logind knows about the user's session, as framebridge-input asks it too.
static class Login
{
    const string Library = "libsystemd.so.0";
    [DllImport(Library)] static extern int sd_bus_open_system(out IntPtr bus);
    [DllImport(Library)] static extern IntPtr sd_bus_flush_close_unref(IntPtr bus);
    [DllImport(Library)] static extern int sd_bus_get_property_trivial(IntPtr bus, [MarshalAs(UnmanagedType.LPUTF8Str)] string service, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string api, [MarshalAs(UnmanagedType.LPUTF8Str)] string member, IntPtr noError, byte type, out int value);
    [DllImport(Library)] static extern int sd_bus_set_method_call_timeout(IntPtr bus, ulong microseconds);

    // Unknown counts as open: the service refuses a locked one for sure.
    public static bool Locked()
    {
        try
        {
            if (sd_bus_open_system(out var bus) < 0)
            {
                return false;
            }
            sd_bus_set_method_call_timeout(bus, 300000);
            var known = sd_bus_get_property_trivial(bus, "org.freedesktop.login1", "/org/freedesktop/login1/session/auto",
                                                    "org.freedesktop.login1.Session", "LockedHint", IntPtr.Zero, (byte)'b', out var locked);
            sd_bus_flush_close_unref(bus);
            return known >= 0 && locked != 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
