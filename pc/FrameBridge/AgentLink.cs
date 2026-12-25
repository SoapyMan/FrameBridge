using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace FrameBridge;

enum LinkState { Disconnected, Connecting, Connected }

// Keeps one ssh session to framebridge-agent on the Frame, reconnecting with a
// growing pause while the Frame sleeps or is away. The agent's stdin/stdout
// carry protocol frames; its stderr goes to the log. Events are raised on
// background threads.
sealed class AgentLink : IDisposable
{
    readonly Func<Settings> settings_;
    readonly BlockingCollection<byte[]> outgoing_ = new(4096);
    readonly CancellationTokenSource stop_ = new();
    readonly AutoResetEvent wake_ = new(false);
    readonly Thread thread_;
    Process? process_;
    volatile LinkState state_ = LinkState.Disconnected;
    long lastReceived_;

    public event Action<LinkState>? StateChanged;
    public event Action<string>? StatusReceived;
    public event Action<string>? ClipboardReceived;
    public event Action? Connected;
    // ssh got in but found no agent, or the Frame refused the key: setup
    // would help. Raised from the link's thread.
    public event Action<SetupReason>? SetupNeeded;
    // Whether a keyboard is open on the Frame (SteamVR's or Full Keyboard's),
    // or None when the agent can't tell or went away.
    public event Action<PanelState>? PanelReceived;
    // Whether the Frame's headset is on, when that changes, and whether a
    // controller was on then (true from an agent that doesn't say).
    public event Action<bool, bool>? HeadsetReceived;
    // The Frame's battery, at the start of a connection and as it changes.
    public event Action<Battery>? BatteryReceived;
    // The PNG a Screenshot frame asked for; null when the Frame has none.
    public event Action<byte[]?>? PictureReceived;
    byte[]? picture_; // being received, part by part
    // The named Frame was found at another address. Raised from the link's
    // thread; the session goes on there either way.
    public event Action<string>? AddressFound;

    public LinkState State => state_;
    public string AgentInfo { get; private set; } = "";

    public AgentLink(Func<Settings> settings)
    {
        settings_ = settings;
        thread_ = new Thread(Run) { IsBackground = true, Name = "agent link" };
    }

    // Separate from the constructor, so handlers are attached before any event.
    public void Start() => thread_.Start();

    // Drops the frame instead of blocking when the link is down or backed up:
    // keys sent into a dead link would arrive late and out of context.
    public void Send(byte[] frame)
    {
        if (state_ == LinkState.Connected)
        {
            outgoing_.TryAdd(frame);
        }
    }

    // Ends the current session; the loop connects again at once.
    // Also ends the wait between attempts, so a new address is tried at once.
    public void Reconnect()
    {
        wake_.Set();
        try
        {
            process_?.Kill(true);
        }
        catch (InvalidOperationException)
        {
        }
    }

    void SetState(LinkState state)
    {
        if (state_ != state)
        {
            state_ = state;
            StateChanged?.Invoke(state);
        }
    }

    void Run()
    {
        var pause = TimeSpan.FromSeconds(2);
        while (!stop_.IsCancellationRequested)
        {
            var ran = TimeSpan.Zero;
            try
            {
                var started = Stopwatch.StartNew();
                Session();
                ran = started.Elapsed;
            }
            catch (Exception error)
            {
                Log.Write("link: " + error.Message);
            }
            SetState(LinkState.Disconnected);
            while (outgoing_.TryTake(out _))
            {
            }
            // A session that lasted a while was a real one: retry quickly.
            pause = ran > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(2)
                                                   : TimeSpan.FromSeconds(Math.Min(30, pause.TotalSeconds * 2));
            WaitHandle.WaitAny(new[] { stop_.Token.WaitHandle, wake_ }, pause);
        }
    }

    static string Quote(string argument) =>
        argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0
            ? argument
            : "\"" + argument.Replace("\"", "\\\"") + "\"";

    // The address to try: where the named Frame answers now, or the saved
    // one when it isn't heard (Developer Mode off, another network, asleep).
    public static string Locate(Settings settings)
    {
        if (settings.FrameName.Length == 0)
        {
            return settings.Host;
        }
        var frames = FrameDiscovery.FindAsync(TimeSpan.FromSeconds(1.5)).GetAwaiter().GetResult();
        var frame = frames.FirstOrDefault(found => string.Equals(found.Name, settings.FrameName, StringComparison.OrdinalIgnoreCase));
        return frame?.Address ?? settings.Host;
    }

    void Session()
    {
        var settings = settings_();
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            return; // nowhere to go until the user names the Frame
        }
        SetState(LinkState.Connecting);
        var host = Locate(settings);
        if (host != settings.Host)
        {
            Log.Write("link: the Frame is at a new address");
            AddressFound?.Invoke(host);
        }
        var arguments = new List<string>
        {
            "-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=5",
            "-o", "ServerAliveInterval=5", "-o", "ServerAliveCountMax=3",
            "-p", settings.Port.ToString(),
        };
        arguments.AddRange(settings.HostKeyOptions());
        if (!string.IsNullOrWhiteSpace(settings.IdentityFile))
        {
            arguments.Add("-i");
            arguments.Add(settings.IdentityFile);
        }
        arguments.Add($"{settings.User}@{host}");
        arguments.Add(settings.AgentCommand);
        var info = new ProcessStartInfo(settings.SshPath, string.Join(' ', arguments.Select(Quote)))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException("ssh did not start");
        process_ = process;
        var refused = false;
        process.ErrorDataReceived += (_, line) =>
        {
            if (!string.IsNullOrEmpty(line.Data))
            {
                // OpenSSH's own message, in English whatever the locale.
                refused |= line.Data.Contains("Permission denied (");
                Log.Write("agent: " + line.Data);
            }
        };
        process.BeginErrorReadLine();
        var input = process.StandardInput.BaseStream;
        var output = process.StandardOutput.BaseStream;
        try
        {
            var hello = Encoding.ASCII.GetBytes(Protocol.Hello);
            input.Write(hello);
            input.Flush();
            var line = ReadLine(output);
            if (line == null || !line.StartsWith("OK 2 "))
            {
                Log.Write("link: no agent at " + host + (line != null ? ": " + line : ""));
                // 127: the shell on the Frame found no such command.
                if (line == null && process.WaitForExit(3000))
                {
                    if (process.ExitCode == 127)
                    {
                        SetupNeeded?.Invoke(SetupReason.NoAgent);
                    }
                    else if (refused)
                    {
                        SetupNeeded?.Invoke(SetupReason.NoKeyLogin);
                    }
                }
                return;
            }
            AgentInfo = line[5..];
            Log.Write("link: connected, " + AgentInfo);
            Interlocked.Exchange(ref lastReceived_, Environment.TickCount64);
            picture_ = null; // a part of one went with the old connection
            SetState(LinkState.Connected);
            outgoing_.TryAdd(Protocol.SettingsFrame(new[]
            {
                new KeyValuePair<string, string>("clipboard", Settings.ModeName(settings.Clipboard)),
                new KeyValuePair<string, string>("mouse", Settings.MouseName(settings.MouseInVr)),
            }));
            Connected?.Invoke();

            using var done = CancellationTokenSource.CreateLinkedTokenSource(stop_.Token);
            var writer = new Thread(() => Write(input, done.Token)) { IsBackground = true, Name = "agent writer", Priority = ThreadPriority.Highest };
            writer.Start();
            var watchdog = new Thread(() =>
            {
                // A Frame that went to sleep keeps the TCP link open but silent.
                while (!done.IsCancellationRequested)
                {
                    done.Token.WaitHandle.WaitOne(500);
                    if (Environment.TickCount64 - Interlocked.Read(ref lastReceived_) > Protocol.TimeoutMs)
                    {
                        Log.Write("link: agent silent, reconnecting");
                        Reconnect();
                        return;
                    }
                }
            }) { IsBackground = true, Name = "agent watchdog" };
            watchdog.Start();
            try
            {
                while (Protocol.Read(output) is { } frame)
                {
                    Interlocked.Exchange(ref lastReceived_, Environment.TickCount64);
                    Dispatch(frame.Type, frame.Payload);
                }
            }
            finally
            {
                done.Cancel();
                writer.Join(1000);
            }
            Log.Write("link: closed");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            process_ = null;
        }
    }

    void Dispatch(byte type, byte[] payload)
    {
        switch (type)
        {
        case Protocol.Status when payload.Length >= 1:
            var text = Encoding.UTF8.GetString(payload, 1, payload.Length - 1);
            Log.Write("agent status: " + text);
            StatusReceived?.Invoke(text);
            break;
        case Protocol.Panel when payload.Length >= 3:
            PanelReceived?.Invoke(new PanelState(payload[0] != 0, (PanelTarget)payload[1], payload[2] != 0,
                                                 Encoding.UTF8.GetString(payload, 3, payload.Length - 3)));
            break;
        case Protocol.Headset when payload.Length >= 1:
            HeadsetReceived?.Invoke(payload[0] != 0, payload.Length < 2 || payload[1] != 0);
            break;
        case Protocol.Battery when payload.Length >= 3 && payload[1] <= (byte)BatteryState.Full:
            BatteryReceived?.Invoke(new Battery(Math.Min((int)payload[0], 100), (BatteryState)payload[1], payload[2] != 0));
            break;
        case Protocol.Picture when payload.Length >= 8:
            TakePicture(BinaryPrimitives.ReadUInt32LittleEndian(payload),
                        BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(4)), payload.AsSpan(8));
            break;
        case Protocol.Clipboard when payload.Length >= 8:
            ClipboardReceived?.Invoke(Encoding.UTF8.GetString(payload, 8, payload.Length - 8));
            break;
        }
    }

    void TakePicture(uint size, uint offset, ReadOnlySpan<byte> part)
    {
        if (size == 0 || size > Protocol.MaxPictureBytes)
        {
            picture_ = null;
            PictureReceived?.Invoke(null);
            return;
        }
        if (offset == 0)
        {
            picture_ = new byte[size];
        }
        if (picture_ == null || picture_.Length != size || (long)offset + part.Length > size)
        {
            picture_ = null; // parts come in order: this one belongs to no picture
            return;
        }
        part.CopyTo(picture_.AsSpan((int)offset));
        if (offset + part.Length == size)
        {
            var whole = picture_;
            picture_ = null;
            PictureReceived?.Invoke(whole);
        }
    }

    void Write(Stream input, CancellationToken token)
    {
        var heartbeat = Protocol.Frame(Protocol.Heartbeat, ReadOnlySpan<byte>.Empty);
        var batch = new FrameBatch();
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!outgoing_.TryTake(out var frame, Protocol.HeartbeatMs, token))
                {
                    frame = heartbeat;
                }
                // Every key goes out at once. What piled up behind a slow
                // write goes together, its mouse motion added up.
                batch.Clear();
                batch.Add(frame);
                while (batch.Length < 16 * 1024 && outgoing_.TryTake(out frame))
                {
                    batch.Add(frame);
                }
                input.Write(batch.Bytes);
                input.Flush();
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    static string? ReadLine(Stream stream)
    {
        var bytes = new List<byte>();
        while (bytes.Count < 256)
        {
            var value = stream.ReadByte();
            if (value < 0)
            {
                return null;
            }
            if (value == '\n')
            {
                return Encoding.UTF8.GetString(bytes.ToArray());
            }
            bytes.Add((byte)value);
        }
        return null;
    }

    public void Dispose()
    {
        stop_.Cancel();
        Reconnect();
        if (thread_.IsAlive)
        {
            thread_.Join(2000);
        }
    }
}

enum PanelTarget : byte { None = 0, Local = 1, SteamField = 2, SteamStream = 3, Moonlight = 4 }

// Whether SteamVR's keyboard is open on the Frame and what it opened for
// (the agent's PANEL frame); Language stays empty for that keyboard.
readonly record struct PanelState(bool Shown, PanelTarget Target, bool Typing, string Language)
{
    public static readonly PanelState None = new(false, PanelTarget.None, false, "");
    public bool Stream => Target is PanelTarget.SteamStream or PanelTarget.Moonlight;
}

enum SetupReason
{
    NoAgent,
    NoKeyLogin,
}
