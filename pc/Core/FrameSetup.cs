using System.Diagnostics;
using System.Text;

namespace FrameBridge;

enum SetupStep { Ssh, Login, Install, Connection }
enum SetupMark { Unknown, Busy, Ok, Warn, Bad }

// The setup's window. Show() and Say() may come from any thread, also after
// the window closed; the rest comes on the UI thread.
interface ISetupView
{
    string Address { get; set; }
    string User { get; set; }
    void FocusAddress();
    void Show(SetupStep step, SetupMark mark, string detail);
    void Say(string line); // a line for the details
    // What can be pressed may have changed (Busy, CanReinstall).
    void Update();
    bool Confirm(string text); // OK or cancel
    bool Ask(string text);     // yes or no
    // Several Frames answered: calls `use` with the one the user picks.
    void Choose(IReadOnlyList<FrameDiscovery.Found> frames, Func<FrameDiscovery.Found, Task> use);
    void OfferSshInstall(bool offered);
    // Has the system install its SSH client; returns when that is over.
    Task InstallSshAsync();
    // Runs a program where it can ask the user for a password itself.
    Task RunInConsoleAsync(string program, IEnumerable<string> arguments);
}

// "Set up the Frame…": one window with the four things a working link needs,
// each with its state, checked when the window opens:
//   1. the SSH client (ssh, scp, ssh-keygen),
//   2. key login to the Frame,
//   3. FrameBridge on the Frame (agent version, driver registered),
//   4. the connection (the tray link, and whether SteamVR loaded the driver).
// "Set up" does only what is missing; "Reinstall on the Frame" installs again.
//
// "Find" asks the network for Frames in Developer Mode (FrameDiscovery).
//
// Key login: when the current settings can't log in, a key of FrameBridge's
// own (~/.ssh/framebridge_rsa, no passphrase: the devkit service
// takes RSA keys only) is made and put into the Frame's authorized_keys:
//   - through the Frame's devkit service, approved in the headset, no password;
//   - else by ssh in a console window of its own, where ssh itself asks for
//     the Frame's password once. FrameBridge never sees, logs or stores it.
//
// Install: the Frame package (frame/FrameBridge-*-aarch64.AppImage next to
// the helper) is copied to /tmp on the Frame, run with --install and deleted.
sealed class FrameSetup : IDisposable
{
    // What the Frame reported: the probe's "key value" lines.
    sealed record FrameState(string Agent, bool Driver, bool Registered, bool SteamVr, bool Loaded);

    readonly Settings settings_;
    readonly AgentLink link_;
    readonly ISetupView view_;
    readonly SynchronizationContext ui_;
    bool changed_, busy_, loginOk_;
    FrameState? frame_;

    // On the UI thread; every call below too.
    public FrameSetup(Settings settings, AgentLink link, ISetupView view)
    {
        settings_ = settings;
        link_ = link;
        view_ = view;
        ui_ = SynchronizationContext.Current ?? throw new InvalidOperationException("needs the UI thread");
        link_.StateChanged += OnLink;
    }

    public void Dispose() => link_.StateChanged -= OnLink;

    // True when the address, user, key or the Frame's install changed: the
    // link should reconnect.
    public bool Changed => changed_;
    public bool Busy => busy_;
    public bool CanReinstall => !busy_ && loginOk_ && FramePackage.Path != null;

    // --- what the window's buttons do -----------------------------------------

    public Task Begin() => string.IsNullOrWhiteSpace(settings_.Host) ? Find() : Check();
    public Task Find() => Do(FindAsync, needAddress: false);
    public Task Check() => Do(CheckAsync);
    public Task SetUp() => Do(SetupAsync);
    public Task Reinstall() => Do(() => InstallAsync(force: true));
    public Task InstallSsh() => Do(InstallSshAsync);

    async Task Do(Func<Task> work, bool needAddress = true)
    {
        if (busy_)
        {
            return;
        }
        busy_ = true;
        view_.Update();
        try
        {
            if (TakeFields() || !needAddress)
            {
                await work();
            }
        }
        catch (Exception error)
        {
            view_.Say(error.Message);
            Log.Write("frame setup failed: " + error.GetType().Name);
        }
        finally
        {
            busy_ = false;
            view_.Update();
        }
    }

    // The address and user from the fields, saved when they changed.
    bool TakeFields()
    {
        var host = view_.Address.Trim();
        var user = view_.User.Trim();
        if (user.Length == 0)
        {
            user = "steamos";
            view_.User = user;
        }
        if (host != settings_.Host || user != settings_.User)
        {
            settings_.FrameName = ""; // a typed address is used as it is
            settings_.Host = host;
            settings_.User = user;
            settings_.Save();
            changed_ = true;
        }
        if (host.Length == 0)
        {
            view_.Show(SetupStep.Login, SetupMark.Unknown, Ui.T("setup.need_address"));
            view_.FocusAddress();
            return false;
        }
        return true;
    }

    // --- the steps ---------------------------------------------------------

    async Task FindAsync()
    {
        view_.Show(SetupStep.Login, SetupMark.Busy, Ui.T("setup.find.searching"));
        var frames = await FrameDiscovery.FindAsync(TimeSpan.FromSeconds(3));
        if (frames.Count == 0)
        {
            view_.Show(SetupStep.Login, SetupMark.Warn, Ui.T("setup.find.none"));
            return;
        }
        if (frames.Count == 1)
        {
            await UseFound(frames[0]);
            return;
        }
        view_.Show(SetupStep.Login, SetupMark.Unknown, string.Format(Ui.T("setup.find.many"), frames.Count));
        view_.Choose(frames, frame => Do(() => UseFound(frame), needAddress: false));
    }

    async Task UseFound(FrameDiscovery.Found frame)
    {
        view_.Say(string.Format(Ui.T("setup.find.found"), frame.Name, frame.Address));
        view_.Address = frame.Address;
        if (await FrameDiscovery.LoginAsync(frame.Address) is { Length: > 0 } login)
        {
            view_.User = login;
        }
        TakeFields();
        if (settings_.FrameName != frame.Name)
        {
            settings_.FrameName = frame.Name; // followed to new addresses from now on
            settings_.Save();
            changed_ = true;
        }
        await CheckAsync();
    }

    async Task CheckAsync()
    {
        if (!CheckSsh())
        {
            return;
        }
        view_.Show(SetupStep.Login, SetupMark.Busy, Ui.T("setup.login.checking"));
        view_.Show(SetupStep.Install, SetupMark.Unknown, "");
        view_.Show(SetupStep.Connection, SetupMark.Unknown, "");
        var (code, output, refused) = await CaptureSshAsync(ProbeCommand);
        loginOk_ = code == 0;
        if (!loginOk_)
        {
            view_.Show(SetupStep.Login, SetupMark.Bad, Ui.T(refused ? "setup.login.refused" : "setup.login.unreachable"));
            return;
        }
        view_.Show(SetupStep.Login, SetupMark.Ok, string.Format(Ui.T("setup.login.ok"), settings_.User, settings_.Host));
        frame_ = ParseProbe(output);
        ShowInstall();
        ShowConnection();
    }

    async Task SetupAsync()
    {
        if (!CheckSsh())
        {
            return;
        }
        await CheckAsync();
        if (!loginOk_ && !await PairAsync())
        {
            return;
        }
        if (frame_ == null || frame_.Agent == "-" || !frame_.Driver || !frame_.Registered || Outdated())
        {
            await InstallAsync(force: false);
        }
        else
        {
            view_.Say(Ui.T("setup.already"));
            await ConnectAsync();
        }
    }

    bool CheckSsh()
    {
        if (File.Exists(settings_.SshPath) || InPath(settings_.SshPath))
        {
            view_.Show(SetupStep.Ssh, SetupMark.Ok, settings_.SshPath);
            view_.OfferSshInstall(false);
            return true;
        }
        view_.Show(SetupStep.Ssh, SetupMark.Bad, string.Format(Ui.T("setup.ssh.missing"), settings_.SshPath));
        view_.OfferSshInstall(true);
        view_.Show(SetupStep.Login, SetupMark.Unknown, "");
        return false;
    }

    // A bare "ssh", as on Linux, is looked for where the shell would. Windows
    // names its own client by its path.
    static bool InPath(string program) =>
        !OperatingSystem.IsWindows() && !program.Contains('/') &&
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(folder => File.Exists(Path.Combine(folder, program)));

    async Task InstallSshAsync()
    {
        view_.Show(SetupStep.Ssh, SetupMark.Busy, Ui.T("setup.ssh.installing"));
        await view_.InstallSshAsync();
        await CheckAsync();
    }

    async Task<bool> PairAsync()
    {
        var key = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "framebridge_rsa");
        if (!File.Exists(key))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(key)!);
            var made = await RunAsync(Tool("ssh-keygen"), new[] { "-q", "-t", "rsa", "-b", "3072", "-N", "", "-C", "framebridge", "-f", key }, quiet: true);
            if (made != 0 || !File.Exists(key + ".pub"))
            {
                view_.Show(SetupStep.Login, SetupMark.Bad, Ui.T("setup.key_failed"));
                return false;
            }
            view_.Say(Ui.T("setup.key_made") + " " + key);
        }
        if (!string.Equals(settings_.IdentityFile, key, StringComparison.OrdinalIgnoreCase))
        {
            settings_.IdentityFile = key;
            settings_.Save();
            changed_ = true;
        }
        await CheckAsync();
        if (loginOk_)
        {
            return true;
        }

        // The public key is one line, "ssh-rsa <base64> framebridge": no
        // quotes, so it goes into the remote command as it is.
        var publicKey = File.ReadAllText(key + ".pub").Trim();
        if (publicKey.Contains('\'') || publicKey.Contains('\n') || publicKey.Split(' ').Length < 2)
        {
            view_.Show(SetupStep.Login, SetupMark.Bad, Ui.T("setup.key_failed"));
            return false;
        }
        if (await FrameDiscovery.LoginAsync(settings_.Host) != null)
        {
            if (await PairInHeadsetAsync(publicKey))
            {
                return true;
            }
            view_.Say(Ui.T("setup.pair.fallback"));
        }
        if (!view_.Confirm(string.Format(Ui.T("setup.password"), settings_.User)))
        {
            return false;
        }
        view_.Show(SetupStep.Login, SetupMark.Busy, Ui.T("setup.login.pairing"));
        var command = "umask 077; mkdir -p ~/.ssh; grep -qxF '" + publicKey + "' ~/.ssh/authorized_keys 2>/dev/null || echo '" +
                      publicKey + "' >> ~/.ssh/authorized_keys";
        await view_.RunInConsoleAsync(settings_.SshPath, settings_.HostKeyOptions().Concat(new[]
        {
            "-o", "PubkeyAuthentication=no", "-o", "ConnectTimeout=10",
            "-p", settings_.Port.ToString(), "--", $"{settings_.User}@{settings_.Host}", command,
        }));
        await CheckAsync();
        if (loginOk_)
        {
            Log.Write("frame setup: key login set up");
        }
        return loginOk_;
    }

    // Through the Frame's devkit service: the request waits in the headset
    // until approved there. Steam refuses it at once unless "Pair new host"
    // is open, so it is asked again for two minutes while the user opens it.
    async Task<bool> PairInHeadsetAsync(string publicKey)
    {
        if (!view_.Confirm(Ui.T("setup.pair.howto")))
        {
            return false;
        }
        var name = "framebridge@" + new string(Environment.MachineName.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(2);
        view_.Show(SetupStep.Login, SetupMark.Busy, string.Format(Ui.T("setup.pair.waiting"), name));
        while (true)
        {
            var refusal = await FrameDiscovery.RegisterAsync(settings_.Host, publicKey, name);
            if (refusal == null)
            {
                break;
            }
            view_.Say(refusal);
            if (!refusal.Contains("pairing", StringComparison.OrdinalIgnoreCase) || DateTime.UtcNow > deadline)
            {
                view_.Show(SetupStep.Login, SetupMark.Bad, Ui.T("setup.pair.failed") + " " + refusal);
                return false;
            }
            await Task.Delay(3000);
        }
        // Approval also turns sshd on, which may take a moment to answer.
        for (var i = 0; i < 10; ++i)
        {
            await CheckAsync();
            if (loginOk_)
            {
                Log.Write("frame setup: paired through the devkit service");
                return true;
            }
            await Task.Delay(1000);
        }
        view_.Show(SetupStep.Login, SetupMark.Bad, Ui.T("setup.pair.no_login"));
        return false;
    }

    async Task InstallAsync(bool force)
    {
        var package = FramePackage.Path;
        if (package == null)
        {
            view_.Show(SetupStep.Install, SetupMark.Bad, Ui.T("setup.no_package"));
            return;
        }
        view_.Show(SetupStep.Install, SetupMark.Busy, Ui.T("setup.installing") + " " + Path.GetFileName(package));
        view_.Say(Ui.T("setup.installing") + " " + Path.GetFileName(package));
        const string remote = "/tmp/framebridge-setup.AppImage";
        var copy = new List<string> { "-q", "-o", "BatchMode=yes", "-P", settings_.Port.ToString() };
        copy.AddRange(settings_.HostKeyOptions());
        AddIdentity(copy);
        copy.Add("--");
        copy.Add(package);
        copy.Add($"{settings_.User}@{settings_.Host}:{remote}");
        if (await RunAsync(Tool("scp"), copy, quiet: false) != 0)
        {
            view_.Show(SetupStep.Install, SetupMark.Bad, Ui.T("setup.install_failed"));
            return;
        }
        // Extracted rather than mounted: no FUSE needed in an SSH session.
        var result = await SshAsync(
            $"chmod 755 {remote} && APPIMAGE_EXTRACT_AND_RUN=1 {remote} --install; r=$?; rm -f {remote}; exit $r", quiet: false);
        if (result != 0)
        {
            view_.Show(SetupStep.Install, SetupMark.Bad, Ui.T("setup.install_failed"));
            return;
        }
        Log.Write(force ? "frame setup: reinstalled on the Frame" : "frame setup: installed on the Frame");
        changed_ = true;
        await CheckAsync();
        if (frame_ is { SteamVr: true })
        {
            await RestartSteamVrAsync();
        }
        await ConnectAsync();
    }

    // A running SteamVR keeps the driver it loaded at its start, the old one
    // after an update: offer to restart it, as it interrupts whatever runs in
    // VR. SteamOS runs SteamVR as the user unit steamvr.service, whose own
    // stop and start steps a restart goes through.
    async Task RestartSteamVrAsync()
    {
        if (!view_.Ask(Ui.T("setup.steamvr.ask")))
        {
            view_.Show(SetupStep.Connection, SetupMark.Warn, Ui.T("setup.connection.restart_steamvr"));
            return;
        }
        view_.Show(SetupStep.Connection, SetupMark.Busy, Ui.T("setup.steamvr.restarting"));
        view_.Say(Ui.T("setup.steamvr.restarting"));
        if (await SshAsync("systemctl --user restart steamvr.service", quiet: false) != 0)
        {
            view_.Say(Ui.T("setup.steamvr.failed"));
            view_.Show(SetupStep.Connection, SetupMark.Warn, Ui.T("setup.steamvr.failed"));
            return;
        }
        Log.Write("frame setup: SteamVR restarted");
        // The driver is loaded once its socket is there.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        do
        {
            await Task.Delay(2000);
            await CheckAsync();
        } while (frame_ is { Loaded: false } && DateTime.UtcNow < deadline);
    }

    // Reconnects the tray link and waits for it: the real test of the setup.
    async Task ConnectAsync()
    {
        view_.Show(SetupStep.Connection, SetupMark.Busy, Ui.T("setup.connection.connecting"));
        link_.Reconnect();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        await Task.Delay(500);
        while (link_.State != LinkState.Connected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250);
        }
        changed_ = false; // already reconnected
        ShowConnection();
    }

    void OnLink(LinkState state)
    {
        if (!busy_)
        {
            ui_.Post(_ => ShowConnection(), null);
        }
    }

    // --- the Frame's state -------------------------------------------------

    const string ProbeCommand =
        "a=$HOME/.local/bin/framebridge-agent; " +
        "if [ -x \"$a\" ]; then echo \"agent $(\"$a\" --version | awk '{print $2}')\"; else echo 'agent -'; fi; " +
        "d=$HOME/.local/share/framebridge/driver/framebridge; " +
        "[ -f \"$d/bin/linuxarm64/driver_framebridge.so\" ] && echo 'driver yes' || echo 'driver -'; " +
        "grep -q framebridge \"$HOME/.config/openvr/openvrpaths.vrpath\" 2>/dev/null && echo 'registered yes' || echo 'registered -'; " +
        "pgrep -x vrserver >/dev/null && echo 'steamvr yes' || echo 'steamvr -'; " +
        "[ -S \"/run/user/$(id -u)/framebridge-laser.sock\" ] && echo 'loaded yes' || echo 'loaded -'";

    static FrameState ParseProbe(string output)
    {
        var values = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', 2))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0])
            .ToDictionary(group => group.Key, group => group.First()[1]);
        string Value(string key) => values.TryGetValue(key, out var value) ? value : "-";
        return new FrameState(Value("agent"), Value("driver") == "yes", Value("registered") == "yes", Value("steamvr") == "yes",
            Value("loaded") == "yes");
    }

    bool Outdated() =>
        frame_ != null && Version.TryParse(frame_.Agent, out var agent) && FramePackage.Version is { } package && agent < package;

    void ShowInstall()
    {
        if (frame_ == null)
        {
            return;
        }
        if (frame_.Agent == "-")
        {
            view_.Show(SetupStep.Install, SetupMark.Bad, Ui.T("setup.install.missing"));
        }
        else if (!frame_.Driver || !frame_.Registered)
        {
            view_.Show(SetupStep.Install, SetupMark.Warn, string.Format(Ui.T("setup.install.no_driver"), frame_.Agent));
        }
        else if (Outdated())
        {
            view_.Show(SetupStep.Install, SetupMark.Warn, string.Format(Ui.T("setup.install.outdated"), frame_.Agent, FramePackage.Version));
        }
        else
        {
            view_.Show(SetupStep.Install, SetupMark.Ok, string.Format(Ui.T("setup.install.ok"), frame_.Agent));
        }
    }

    void ShowConnection()
    {
        var connected = link_.State == LinkState.Connected;
        var steamVr = frame_ == null ? "" : !frame_.SteamVr ? Ui.T("setup.connection.no_steamvr")
            : frame_.Loaded ? Ui.T("setup.connection.driver_loaded") : Ui.T("setup.connection.restart_steamvr");
        if (connected)
        {
            var mark = frame_ != null && frame_.SteamVr && !frame_.Loaded ? SetupMark.Warn : SetupMark.Ok;
            view_.Show(SetupStep.Connection, mark, (Ui.T("setup.connection.ok") + " " + link_.AgentInfo + "\n" + steamVr).Trim());
        }
        else if (link_.State == LinkState.Connecting)
        {
            view_.Show(SetupStep.Connection, SetupMark.Busy, Ui.T("setup.connection.connecting"));
        }
        else
        {
            view_.Show(SetupStep.Connection, loginOk_ ? SetupMark.Bad : SetupMark.Unknown, loginOk_ ? Ui.T("setup.connection.none") : "");
        }
    }

    // ssh's own companion: next to it, and named like it (ssh.exe, scp.exe).
    string Tool(string name)
    {
        name += Path.GetExtension(settings_.SshPath);
        var folder = Path.GetDirectoryName(settings_.SshPath);
        var path = folder == null ? name : Path.Combine(folder, name);
        return File.Exists(path) ? path : name;
    }

    void AddIdentity(List<string> arguments)
    {
        if (!string.IsNullOrWhiteSpace(settings_.IdentityFile))
        {
            arguments.Add("-i");
            arguments.Add(settings_.IdentityFile);
        }
    }

    List<string> SshArguments(string command)
    {
        var arguments = new List<string>
        {
            "-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=5",
            "-p", settings_.Port.ToString(),
        };
        arguments.AddRange(settings_.HostKeyOptions());
        AddIdentity(arguments);
        arguments.Add("--");
        arguments.Add($"{settings_.User}@{settings_.Host}");
        arguments.Add(command);
        return arguments;
    }

    Task<int> SshAsync(string command, bool quiet) => RunAsync(settings_.SshPath, SshArguments(command), quiet);

    // The probe's output, and whether the Frame refused the key (OpenSSH's
    // own message, in English whatever the locale).
    async Task<(int Code, string Output, bool Refused)> CaptureSshAsync(string command)
    {
        var output = new StringBuilder();
        var refused = false;
        var code = await RunAsync(settings_.SshPath, SshArguments(command), quiet: true, line =>
        {
            lock (output)
            {
                output.AppendLine(line);
                refused |= line.Contains("Permission denied (");
            }
        });
        return (code, output.ToString(), refused);
    }

    // Runs a tool without a window; its output goes to the log box unless
    // quiet, and to `sink` when given.
    async Task<int> RunAsync(string tool, IEnumerable<string> arguments, bool quiet, Action<string>? sink = null)
    {
        var info = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = new Process { StartInfo = info };
        void Line(string? data)
        {
            if (data == null)
            {
                return;
            }
            sink?.Invoke(data);
            if (!quiet)
            {
                view_.Say(data);
            }
        }
        process.OutputDataReceived += (_, e) => Line(e.Data);
        process.ErrorDataReceived += (_, e) => Line(e.Data);
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync();
        return process.ExitCode;
    }
}
