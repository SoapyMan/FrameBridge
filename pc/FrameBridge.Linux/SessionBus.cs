using System.Collections;
using System.Runtime.InteropServices;

namespace FrameBridge;

// A D-Bus value of any type, with that type's signature.
readonly record struct Variant(string Type, object Value);

// The user's D-Bus through sd-bus, a part of libsystemd: objects that answer
// calls, signals, and calls whose answer nobody waits for. Values are written
// by their signature: arrays from any IEnumerable, structs and dictionary
// entries from object[], bytes from byte[].
//
// sd-bus isn't for several threads at once, so everything happens under one
// lock; the thread that reads the bus waits outside it. Handlers run on that
// thread, under the lock: they must not wait for another thread.
sealed class SessionBus : IDisposable
{
    const string Library = "libsystemd.so.0";
    const short PollIn = 1;
    const int InvalidArgument = 22, Interrupted = 4;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int NativeHandler(IntPtr message, IntPtr data, IntPtr error);

    [DllImport(Library)] static extern int sd_bus_open_user(out IntPtr bus);
    [DllImport(Library)] static extern IntPtr sd_bus_flush_close_unref(IntPtr bus);
    [DllImport(Library)] static extern int sd_bus_get_fd(IntPtr bus);
    [DllImport(Library)] static extern int sd_bus_get_events(IntPtr bus);
    [DllImport(Library)] static extern int sd_bus_process(IntPtr bus, IntPtr none);
    [DllImport(Library)] static extern int sd_bus_flush(IntPtr bus);
    [DllImport(Library)] static extern int sd_bus_send(IntPtr bus, IntPtr message, IntPtr noCookie);
    [DllImport(Library)] static extern int sd_bus_get_unique_name(IntPtr bus, out IntPtr name);
    [DllImport(Library)] static extern int sd_bus_add_object(IntPtr bus, IntPtr noSlot, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, NativeHandler handler, IntPtr data);
    [DllImport(Library)] static extern int sd_bus_add_match(IntPtr bus, IntPtr noSlot, [MarshalAs(UnmanagedType.LPUTF8Str)] string match, NativeHandler handler, IntPtr data);
    [DllImport(Library)] static extern int sd_bus_reply_method_errno(IntPtr call, int error, IntPtr none);
    [DllImport(Library)] static extern int sd_bus_message_new_method_return(IntPtr call, out IntPtr message);
    [DllImport(Library)] static extern int sd_bus_message_new_signal(IntPtr bus, out IntPtr message, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string api, [MarshalAs(UnmanagedType.LPUTF8Str)] string member);
    [DllImport(Library)] static extern int sd_bus_message_new_method_call(IntPtr bus, out IntPtr message, [MarshalAs(UnmanagedType.LPUTF8Str)] string service, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string api, [MarshalAs(UnmanagedType.LPUTF8Str)] string member);
    [DllImport(Library)] static extern int sd_bus_message_set_expect_reply(IntPtr message, int expect);
    [DllImport(Library)] static extern IntPtr sd_bus_message_unref(IntPtr message);
    [DllImport(Library)] static extern IntPtr sd_bus_message_get_interface(IntPtr message);
    [DllImport(Library)] static extern IntPtr sd_bus_message_get_member(IntPtr message);
    [DllImport(Library)] static extern int sd_bus_message_append_basic(IntPtr message, byte type, IntPtr value);
    [DllImport(Library)] static extern int sd_bus_message_append_basic(IntPtr message, byte type, ref long value);
    [DllImport(Library)] static extern int sd_bus_message_append_array(IntPtr message, byte type, byte[] values, nuint size);
    [DllImport(Library)] static extern int sd_bus_message_open_container(IntPtr message, byte type, [MarshalAs(UnmanagedType.LPUTF8Str)] string contents);
    [DllImport(Library)] static extern int sd_bus_message_close_container(IntPtr message);
    [DllImport(Library)] static extern int sd_bus_message_read_basic(IntPtr message, byte type, out long value);
    [DllImport(Library)] static extern int sd_bus_message_enter_container(IntPtr message, byte type, [MarshalAs(UnmanagedType.LPUTF8Str)] string contents);
    [DllImport(Library)] static extern int sd_bus_message_exit_container(IntPtr message);
    [DllImport(Library)] static extern int sd_bus_message_skip(IntPtr message, [MarshalAs(UnmanagedType.LPUTF8Str)] string types);

    [StructLayout(LayoutKind.Sequential)]
    struct PollFd
    {
        public int Fd;
        public short Events, Got;
    }

    [DllImport("libc", SetLastError = true)] static extern int poll([In, Out] PollFd[] fds, nuint count, int timeout);
    [DllImport("libc", SetLastError = true)] static extern int eventfd(uint value, int flags);
    [DllImport("libc")] static extern nint write(int fd, ref ulong value, nuint size);
    [DllImport("libc")] static extern int close(int fd);

    // What a call brings, read in the order of its signature.
    public readonly struct Reader
    {
        readonly IntPtr message_;
        public Reader(IntPtr message) => message_ = message;

        long Basic(char type) => Check(sd_bus_message_read_basic(message_, (byte)type, out var value)) > 0
                                     ? value : throw new FormatException("the message is shorter");
        public int Int() => (int)Basic('i');
        public string String() => Marshal.PtrToStringUTF8((IntPtr)Basic('s')) ?? "";
        public string StringVariant()
        {
            Check(sd_bus_message_enter_container(message_, (byte)'v', "s"));
            var text = String();
            Check(sd_bus_message_exit_container(message_));
            return text;
        }
        public void Skip(string types) => Check(sd_bus_message_skip(message_, types));

        public List<T> Array<T>(string element, Func<Reader, T> read)
        {
            var list = new List<T>();
            var container = element[0] switch { '(' => 'r', '{' => 'e', _ => '\0' };
            Check(sd_bus_message_enter_container(message_, (byte)'a', element));
            // Until the array ends, which a basic type tells by reading none.
            if (container != '\0')
            {
                while (Check(sd_bus_message_enter_container(message_, (byte)container, element[1..^1])) > 0)
                {
                    list.Add(read(this));
                    Check(sd_bus_message_exit_container(message_));
                }
            }
            else
            {
                while (Check(sd_bus_message_at_end(message_, 0)) == 0)
                {
                    list.Add(read(this));
                }
            }
            Check(sd_bus_message_exit_container(message_));
            return list;
        }
    }

    [DllImport(Library)] static extern int sd_bus_message_at_end(IntPtr message, int complete);

    // The answer's signature and values; null when there is no such method.
    public delegate (string Types, object[] Values)? Method(string api, string member, Reader arguments);

    readonly object gate_ = new();
    readonly List<NativeHandler> kept_ = new(); // sd-bus calls them for as long as the bus is open
    readonly int wake_;
    readonly Thread thread_;
    IntPtr bus_;
    volatile bool stopping_;

    // Null, with the reason in the log, when the user has no D-Bus here.
    public static SessionBus? Open()
    {
        try
        {
            Check(sd_bus_open_user(out var bus));
            return new SessionBus(bus);
        }
        catch (Exception error) when (error is IOException or DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("d-bus: " + error.Message);
            return null;
        }
    }

    SessionBus(IntPtr bus)
    {
        bus_ = bus;
        wake_ = eventfd(0, 0x80000); // EFD_CLOEXEC
        thread_ = new Thread(Run) { IsBackground = true, Name = "d-bus" };
    }

    public string Name { get; private set; } = "";

    // Once the objects are there.
    public void Start()
    {
        lock (gate_)
        {
            Check(sd_bus_get_unique_name(bus_, out var name));
            Name = Marshal.PtrToStringUTF8(name) ?? "";
        }
        thread_.Start();
    }

    public void AddObject(string path, Method answer)
    {
        NativeHandler handler = (message, _, _) =>
        {
            // Nothing may be thrown through sd-bus.
            try
            {
                var api = Marshal.PtrToStringUTF8(sd_bus_message_get_interface(message)) ?? "";
                var member = Marshal.PtrToStringUTF8(sd_bus_message_get_member(message)) ?? "";
                if (answer(api, member, new Reader(message)) is not { } reply)
                {
                    return 0; // sd-bus says that there is no such method
                }
                Check(sd_bus_message_new_method_return(message, out var back));
                Send(back, reply.Types, reply.Values);
                return 1;
            }
            catch (Exception)
            {
                return sd_bus_reply_method_errno(message, InvalidArgument, IntPtr.Zero);
            }
        };
        lock (gate_)
        {
            kept_.Add(handler);
            Check(sd_bus_add_object(bus_, IntPtr.Zero, path, handler, IntPtr.Zero));
        }
    }

    // `got` is called for each signal that fits D-Bus's match rule.
    public void Watch(string match, Action<Reader> got)
    {
        NativeHandler handler = (message, _, _) =>
        {
            try
            {
                got(new Reader(message));
            }
            catch (Exception error)
            {
                Log.Write("d-bus: " + error.Message);
            }
            return 0;
        };
        lock (gate_)
        {
            kept_.Add(handler);
            Check(sd_bus_add_match(bus_, IntPtr.Zero, match, handler, IntPtr.Zero));
        }
    }

    public void Signal(string path, string api, string member, string types = "", params object[] values)
    {
        lock (gate_)
        {
            if (bus_ != IntPtr.Zero && sd_bus_message_new_signal(bus_, out var message, path, api, member) >= 0)
            {
                TrySend(message, types, values);
            }
        }
    }

    // Asks for no answer: when nobody is there, nothing happens.
    public void Call(string service, string path, string api, string member, string types, params object[] values)
    {
        lock (gate_)
        {
            if (bus_ != IntPtr.Zero && sd_bus_message_new_method_call(bus_, out var message, service, path, api, member) >= 0)
            {
                sd_bus_message_set_expect_reply(message, 0);
                TrySend(message, types, values);
            }
        }
    }

    // The bus may have gone; its thread logs that.
    void TrySend(IntPtr message, string types, object[] values)
    {
        try
        {
            Send(message, types, values);
        }
        catch (IOException)
        {
        }
    }

    // Lets go of the message.
    void Send(IntPtr message, string types, object[] values)
    {
        try
        {
            WriteAll(message, types, values);
            Check(sd_bus_send(bus_, message, IntPtr.Zero));
            Check(sd_bus_flush(bus_));
        }
        finally
        {
            sd_bus_message_unref(message);
        }
    }

    static void WriteAll(IntPtr message, string types, IEnumerable values)
    {
        var each = values.GetEnumerator();
        foreach (var type in Split(types))
        {
            if (!each.MoveNext())
            {
                throw new ArgumentException("too few values for " + types);
            }
            WriteOne(message, type, each.Current!);
        }
        if (each.MoveNext())
        {
            throw new ArgumentException("too many values for " + types);
        }
    }

    static void WriteOne(IntPtr message, string type, object value)
    {
        switch (type[0])
        {
        case 's' or 'o' or 'g':
            var text = Marshal.StringToCoTaskMemUTF8((string)value);
            try
            {
                Check(sd_bus_message_append_basic(message, (byte)type[0], text));
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
            break;
        case 'i' or 'u' or 'b':
            // Little-endian, as every PC: the low half is the number.
            var number = value is bool on ? (on ? 1 : 0) : Convert.ToInt64(value);
            Check(sd_bus_message_append_basic(message, (byte)type[0], ref number));
            break;
        case 'v':
            var variant = (Variant)value;
            Within(message, 'v', variant.Type, () => WriteOne(message, variant.Type, variant.Value));
            break;
        case 'a' when value is byte[] bytes:
            Check(sd_bus_message_append_array(message, (byte)'y', bytes, (nuint)bytes.Length));
            break;
        case 'a':
            Within(message, 'a', type[1..], () =>
            {
                foreach (var one in (IEnumerable)value)
                {
                    WriteOne(message, type[1..], one!);
                }
            });
            break;
        case '(' or '{':
            Within(message, type[0] == '(' ? 'r' : 'e', type[1..^1], () => WriteAll(message, type[1..^1], (object[])value));
            break;
        default:
            throw new ArgumentException("no such type: " + type);
        }
    }

    static void Within(IntPtr message, char container, string contents, Action write)
    {
        Check(sd_bus_message_open_container(message, (byte)container, contents));
        write();
        Check(sd_bus_message_close_container(message));
    }

    // "ia{sv}av" is "i", "a{sv}", "av".
    internal static List<string> Split(string types)
    {
        var parts = new List<string>();
        for (var at = 0; at < types.Length;)
        {
            var start = at;
            while (types[at] == 'a')
            {
                ++at;
            }
            var depth = 0;
            do
            {
                depth += types[at] is '(' or '{' ? 1 : types[at] is ')' or '}' ? -1 : 0;
                ++at;
            } while (depth > 0);
            parts.Add(types[start..at]);
        }
        return parts;
    }

    static int Check(int result) =>
        result >= 0 ? result : throw new IOException(Marshal.GetPInvokeErrorMessage(-result));

    void Run()
    {
        while (!stopping_)
        {
            var fds = new PollFd[2];
            lock (gate_)
            {
                int result;
                while ((result = sd_bus_process(bus_, IntPtr.Zero)) > 0)
                {
                }
                if (result < 0)
                {
                    Log.Write("d-bus: " + Marshal.GetPInvokeErrorMessage(-result));
                    return;
                }
                fds[0] = new PollFd { Fd = sd_bus_get_fd(bus_), Events = (short)sd_bus_get_events(bus_) };
            }
            fds[1] = new PollFd { Fd = wake_, Events = PollIn };
            if (poll(fds, 2, -1) < 0 && Marshal.GetLastPInvokeError() != Interrupted)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        stopping_ = true;
        ulong one = 1;
        write(wake_, ref one, 8);
        if (thread_.IsAlive)
        {
            thread_.Join();
        }
        lock (gate_)
        {
            sd_bus_flush_close_unref(bus_);
            bus_ = IntPtr.Zero;
        }
        close(wake_);
    }
}
