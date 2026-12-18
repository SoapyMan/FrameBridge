using System.Diagnostics;
using System.Text;

namespace FrameBridge;

// "Set up the Frame…": one window with the four things a working link needs,
// each with its state, checked when the window opens:
//   1. the Windows SSH client (ssh, scp, ssh-keygen),
//   2. key login to the Frame,
//   3. FrameBridge on the Frame (agent version, driver registered),
//   4. the connection (the tray link, and whether SteamVR loaded the driver).
// "Set up" does only what is missing; "Reinstall on the Frame" installs again.
//
// "Find" asks the network for Frames in Developer Mode (FrameDiscovery).
//
// Key login: when the current settings can't log in, a key of FrameBridge's
// own (%USERPROFILE%\.ssh\framebridge_rsa, no passphrase: the devkit service
// takes RSA keys only) is made and put into the Frame's authorized_keys:
//   - through the Frame's devkit service, approved in the headset, no password;
//   - else by ssh in a console window of its own, where ssh itself asks for
//     the Frame's password once. FrameBridge never sees, logs or stores it.
//
// Install: the Frame package (frame\FrameBridge-*-aarch64.AppImage next to
// the helper) is copied to /tmp on the Frame, run with --install and deleted.
sealed class SetupDialog : Form
{
    enum Mark { Unknown, Busy, Ok, Warn, Bad }

    sealed class Step
    {
        public readonly Label Mark = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 12, FontStyle.Bold), Width = 24 };
        public readonly Label Title = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
        public readonly Label Detail = new() { AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText };
    }

    // What the Frame reported: the probe's "key value" lines.
    sealed record FrameState(string Agent, bool Driver, bool Registered, bool SteamVr, bool Loaded);

    readonly Settings settings_;
    readonly AgentLink link_;
    readonly TextBox address_ = new() { Width = 220 };
    readonly TextBox user_ = new() { Width = 110 };
    readonly Button find_ = new() { AutoSize = true };
    readonly Step ssh_ = new(), login_ = new(), install_ = new(), connection_ = new();
    readonly Button installSsh_ = new() { AutoSize = true, Visible = false };
    readonly TextBox log_ = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 500, Height = 160,
        Font = new Font(FontFamily.GenericMonospace, 9), Visible = false,
    };
    readonly LinkLabel details_ = new() { AutoSize = true };
    readonly Button setup_ = new() { AutoSize = true };
    readonly Button reinstall_ = new() { AutoSize = true };
    readonly Button check_ = new() { AutoSize = true };
    readonly Button close_ = new() { AutoSize = true, DialogResult = DialogResult.Cancel };
    bool changed_, busy_, loginOk_;
    FrameState? frame_;

    public SetupDialog(Settings settings, AgentLink link)
    {
        settings_ = settings;
        link_ = link;
        Text = Ui.T("setup.title");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        address_.Text = settings.Host;
        user_.Text = settings.User;
        ssh_.Title.Text = Ui.T("setup.step.ssh");
        login_.Title.Text = Ui.T("setup.step.login");
        install_.Title.Text = Ui.T("setup.step.install");
        connection_.Title.Text = Ui.T("setup.step.connection");
        installSsh_.Text = Ui.T("setup.ssh.install");
        find_.Text = Ui.T("setup.find");
        details_.Text = Ui.T("setup.details");
        setup_.Text = Ui.T("setup.start");
        reinstall_.Text = Ui.T("setup.reinstall");
        check_.Text = Ui.T("setup.check");
        close_.Text = Ui.T("setup.close");

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        var intro = new LinkLabel { Text = Ui.T("setup.intro"), AutoSize = true, MaximumSize = new Size(500, 0) };
        var how = Ui.T("setup.intro.link");
        var at = intro.Text.IndexOf(how, StringComparison.Ordinal);
        intro.LinkArea = at >= 0 ? new LinkArea(at, how.Length) : new LinkArea(0, 0);
        intro.LinkClicked += (_, _) => MessageBox.Show(this, Ui.T("setup.ssh_help"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        layout.Controls.Add(intro);

        var fields = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 6) };
        fields.Controls.Add(new Label { Text = Ui.T("setup.address"), AutoSize = true, Padding = new Padding(0, 4, 0, 0) });
        fields.Controls.Add(address_);
        fields.Controls.Add(find_);
        fields.Controls.Add(new Label { Text = Ui.T("setup.user"), AutoSize = true, Padding = new Padding(8, 4, 0, 0) });
        fields.Controls.Add(user_);
        layout.Controls.Add(fields);

        var steps = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 4, 0, 4) };
        foreach (var step in new[] { ssh_, login_, install_, connection_ })
        {
            var text = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(0, 0, 0, 6) };
            text.Controls.Add(step.Title);
            text.Controls.Add(step.Detail);
            if (step == ssh_)
            {
                text.Controls.Add(installSsh_);
            }
            steps.Controls.Add(step.Mark);
            steps.Controls.Add(text);
            Show(step, Mark.Unknown, "");
        }
        layout.Controls.Add(steps);
        layout.Controls.Add(details_);
        layout.Controls.Add(log_);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(close_);
        buttons.Controls.Add(check_);
        buttons.Controls.Add(reinstall_);
        buttons.Controls.Add(setup_);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = setup_;
        CancelButton = close_;

        details_.LinkClicked += (_, _) => log_.Visible = !log_.Visible;
        setup_.Click += async (_, _) => await Do(SetupAsync);
        reinstall_.Click += async (_, _) => await Do(() => InstallAsync(force: true));
        check_.Click += async (_, _) => await Do(CheckAsync);
        installSsh_.Click += async (_, _) => await Do(InstallSshAsync);
        find_.Click += async (_, _) => await Do(FindAsync, needAddress: false);
        link_.StateChanged += OnLink;
        FormClosed += (_, _) => link_.StateChanged -= OnLink;
        Shown += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(settings_.Host))
            {
                await Do(FindAsync, needAddress: false);
            }
            else
            {
                await Do(CheckAsync);
            }
        };
        UpdateButtons();
    }

    // True when the address, user, key or the Frame's install changed: the
    // link should reconnect.
    public bool Changed => changed_;

    // --- display ---------------------------------------------------------

    static void Show(Step step, Mark mark, string detail)
    {
        (step.Mark.Text, step.Mark.ForeColor) = mark switch
        {
            Mark.Ok => ("✓", Color.FromArgb(30, 140, 60)),
            Mark.Warn => ("!", Color.FromArgb(220, 130, 0)),
            Mark.Bad => ("✗", Color.FromArgb(200, 40, 40)),
            Mark.Busy => ("…", SystemColors.GrayText),
            _ => ("•", SystemColors.GrayText),
        };
        step.Detail.Text = detail;
    }

    void Set(Step step, Mark mark, string detail)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Set(step, mark, detail));
            return;
        }
        Show(step, mark, detail);
    }

    void Say(string line)
    {
        if (IsDisposed)
        {
            return;
        }
        if (InvokeRequired)
        {
            BeginInvoke(() => Say(line));
            return;
        }
        log_.AppendText(line + Environment.NewLine);
    }

    void UpdateButtons()
    {
        foreach (var control in new Control[] { setup_, check_, address_, user_, installSsh_, find_ })
        {
            control.Enabled = !busy_;
        }
        reinstall_.Enabled = !busy_ && loginOk_ && Package() != null;
        close_.Enabled = !busy_;
    }

    async Task Do(Func<Task> work, bool needAddress = true)
    {
        if (busy_)
        {
            return;
        }
        busy_ = true;
        UpdateButtons();
        try
        {
            if (TakeFields() || !needAddress)
            {
                await work();
            }
        }
        catch (Exception error)
        {
            Say(error.Message);
            Log.Write("frame setup failed: " + error.GetType().Name);
        }
        finally
        {
            busy_ = false;
            if (!IsDisposed)
            {
                UpdateButtons();
            }
        }
    }

    // The address and user from the fields, saved when they changed.
    bool TakeFields()
    {
        var host = address_.Text.Trim();
        var user = user_.Text.Trim();
        if (user.Length == 0)
        {
            user = "steamos";
            user_.Text = user;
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
            Show(login_, Mark.Unknown, Ui.T("setup.need_address"));
            address_.Focus();
            return false;
        }
        return true;
    }

    // --- the steps ---------------------------------------------------------

    async Task FindAsync()
    {
        Set(login_, Mark.Busy, Ui.T("setup.find.searching"));
        var frames = await FrameDiscovery.FindAsync(TimeSpan.FromSeconds(3));
        if (frames.Count == 0)
        {
            Set(login_, Mark.Warn, Ui.T("setup.find.none"));
            return;
        }
        if (frames.Count == 1)
        {
            await UseFound(frames[0]);
            return;
        }
        Set(login_, Mark.Unknown, string.Format(Ui.T("setup.find.many"), frames.Count));
        var menu = new ContextMenuStrip();
        foreach (var frame in frames)
        {
            menu.Items.Add($"{frame.Name} ({frame.Address})", null, async (_, _) => await Do(() => UseFound(frame), needAddress: false));
        }
        menu.Show(find_, new Point(0, find_.Height));
    }

    async Task UseFound(FrameDiscovery.Found frame)
    {
        Say(string.Format(Ui.T("setup.find.found"), frame.Name, frame.Address));
        address_.Text = frame.Address;
        if (await FrameDiscovery.LoginAsync(frame.Address) is { Length: > 0 } login)
        {
            user_.Text = login;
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
        Set(login_, Mark.Busy, Ui.T("setup.login.checking"));
        Set(install_, Mark.Unknown, "");
        Set(connection_, Mark.Unknown, "");
        var (code, output, refused) = await CaptureSshAsync(ProbeCommand);
        loginOk_ = code == 0;
        if (!loginOk_)
        {
            Set(login_, Mark.Bad, Ui.T(refused ? "setup.login.refused" : "setup.login.unreachable"));
            return;
        }
        Set(login_, Mark.Ok, string.Format(Ui.T("setup.login.ok"), settings_.User, settings_.Host));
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
            Say(Ui.T("setup.already"));
            await ConnectAsync();
        }
    }

    bool CheckSsh()
    {
        if (File.Exists(settings_.SshPath))
        {
            Set(ssh_, Mark.Ok, settings_.SshPath);
            installSsh_.Visible = false;
            return true;
        }
        Set(ssh_, Mark.Bad, string.Format(Ui.T("setup.ssh.missing"), settings_.SshPath));
        installSsh_.Visible = true;
        Set(login_, Mark.Unknown, "");
        return false;
    }

    // Adds Windows' own OpenSSH client (an optional feature). Windows asks
    // for administrator rights itself.
    async Task InstallSshAsync()
    {
        var info = new ProcessStartInfo("powershell.exe",
            "-NoProfile -Command \"Add-WindowsCapability -Online -Name OpenSSH.Client~~~~0.0.1.0\"")
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        Set(ssh_, Mark.Busy, Ui.T("setup.ssh.installing"));
        try
        {
            using var process = Process.Start(info)!;
            await process.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Declined at the Windows prompt.
        }
        await CheckAsync();
    }

    async Task<bool> PairAsync()
    {
        var key = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "framebridge_rsa");
        if (!File.Exists(key))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(key)!);
            var made = await RunAsync(Tool("ssh-keygen.exe"), new[] { "-q", "-t", "rsa", "-b", "3072", "-N", "", "-C", "framebridge", "-f", key }, quiet: true);
            if (made != 0 || !File.Exists(key + ".pub"))
            {
                Set(login_, Mark.Bad, Ui.T("setup.key_failed"));
                return false;
            }
            Say(Ui.T("setup.key_made") + " " + key);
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
            Set(login_, Mark.Bad, Ui.T("setup.key_failed"));
            return false;
        }
        if (await FrameDiscovery.LoginAsync(settings_.Host) != null)
        {
            if (await PairInHeadsetAsync(publicKey))
            {
                return true;
            }
            Say(Ui.T("setup.pair.fallback"));
        }
        if (MessageBox.Show(this, string.Format(Ui.T("setup.password"), settings_.User), Text, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information) != DialogResult.OK)
        {
            return false;
        }
        Set(login_, Mark.Busy, Ui.T("setup.login.pairing"));
        var command = "umask 077; mkdir -p ~/.ssh; grep -qxF '" + publicKey + "' ~/.ssh/authorized_keys 2>/dev/null || echo '" +
                      publicKey + "' >> ~/.ssh/authorized_keys";
        var pairing = new ProcessStartInfo(settings_.SshPath)
        {
            UseShellExecute = false,
            CreateNoWindow = false, // the console where ssh asks for the password
        };
        foreach (var argument in settings_.HostKeyOptions().Concat(new[]
                 {
                     "-o", "PubkeyAuthentication=no", "-o", "ConnectTimeout=10",
                     "-p", settings_.Port.ToString(), $"{settings_.User}@{settings_.Host}", command,
                 }))
        {
            pairing.ArgumentList.Add(argument);
        }
        using (var process = Process.Start(pairing)!)
        {
            await process.WaitForExitAsync();
        }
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
        if (MessageBox.Show(this, Ui.T("setup.pair.howto"), Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
        {
            return false;
        }
        var name = "framebridge@" + new string(Environment.MachineName.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(2);
        Set(login_, Mark.Busy, string.Format(Ui.T("setup.pair.waiting"), name));
        while (true)
        {
            var refusal = await FrameDiscovery.RegisterAsync(settings_.Host, publicKey, name);
            if (refusal == null)
            {
                break;
            }
            Say(refusal);
            if (!refusal.Contains("pairing", StringComparison.OrdinalIgnoreCase) || DateTime.UtcNow > deadline)
            {
                Set(login_, Mark.Bad, Ui.T("setup.pair.failed") + " " + refusal);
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
        Set(login_, Mark.Bad, Ui.T("setup.pair.no_login"));
        return false;
    }

    async Task InstallAsync(bool force)
    {
        var package = Package();
        if (package == null)
        {
            Set(install_, Mark.Bad, Ui.T("setup.no_package"));
            return;
        }
        Set(install_, Mark.Busy, Ui.T("setup.installing") + " " + Path.GetFileName(package));
        Say(Ui.T("setup.installing") + " " + Path.GetFileName(package));
        const string remote = "/tmp/framebridge-setup.AppImage";
        var copy = new List<string> { "-q", "-o", "BatchMode=yes", "-P", settings_.Port.ToString() };
        copy.AddRange(settings_.HostKeyOptions());
        AddIdentity(copy);
        copy.Add(package);
        copy.Add($"{settings_.User}@{settings_.Host}:{remote}");
        if (await RunAsync(Tool("scp.exe"), copy, quiet: false) != 0)
        {
            Set(install_, Mark.Bad, Ui.T("setup.install_failed"));
            return;
        }
        // Extracted rather than mounted: no FUSE needed in an SSH session.
        var result = await SshAsync(
            $"chmod 755 {remote} && APPIMAGE_EXTRACT_AND_RUN=1 {remote} --install; r=$?; rm -f {remote}; exit $r", quiet: false);
        if (result != 0)
        {
            Set(install_, Mark.Bad, Ui.T("setup.install_failed"));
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
        if (MessageBox.Show(this, Ui.T("setup.steamvr.ask"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            Set(connection_, Mark.Warn, Ui.T("setup.connection.restart_steamvr"));
            return;
        }
        Set(connection_, Mark.Busy, Ui.T("setup.steamvr.restarting"));
        Say(Ui.T("setup.steamvr.restarting"));
        if (await SshAsync("systemctl --user restart steamvr.service", quiet: false) != 0)
        {
            Say(Ui.T("setup.steamvr.failed"));
            Set(connection_, Mark.Warn, Ui.T("setup.steamvr.failed"));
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
        Set(connection_, Mark.Busy, Ui.T("setup.connection.connecting"));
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
            BeginInvoke(ShowConnection);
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
        frame_ != null && Version.TryParse(frame_.Agent, out var agent) && PackageVersion() is { } package && agent < package;

    void ShowInstall()
    {
        if (frame_ == null)
        {
            return;
        }
        if (frame_.Agent == "-")
        {
            Set(install_, Mark.Bad, Ui.T("setup.install.missing"));
        }
        else if (!frame_.Driver || !frame_.Registered)
        {
            Set(install_, Mark.Warn, string.Format(Ui.T("setup.install.no_driver"), frame_.Agent));
        }
        else if (Outdated())
        {
            Set(install_, Mark.Warn, string.Format(Ui.T("setup.install.outdated"), frame_.Agent, PackageVersion()));
        }
        else
        {
            Set(install_, Mark.Ok, string.Format(Ui.T("setup.install.ok"), frame_.Agent));
        }
    }

    void ShowConnection()
    {
        if (IsDisposed)
        {
            return;
        }
        var connected = link_.State == LinkState.Connected;
        var steamVr = frame_ == null ? "" : !frame_.SteamVr ? Ui.T("setup.connection.no_steamvr")
            : frame_.Loaded ? Ui.T("setup.connection.driver_loaded") : Ui.T("setup.connection.restart_steamvr");
        if (connected)
        {
            var mark = frame_ != null && frame_.SteamVr && !frame_.Loaded ? Mark.Warn : Mark.Ok;
            Set(connection_, mark, (Ui.T("setup.connection.ok") + " " + link_.AgentInfo + "\n" + steamVr).Trim());
        }
        else if (link_.State == LinkState.Connecting)
        {
            Set(connection_, Mark.Busy, Ui.T("setup.connection.connecting"));
        }
        else
        {
            Set(connection_, loginOk_ ? Mark.Bad : Mark.Unknown, loginOk_ ? Ui.T("setup.connection.none") : "");
        }
    }

    // --- tools ---------------------------------------------------------------

    static string PackageFolder => Path.Combine(AppContext.BaseDirectory, "frame");

    static string? Package() =>
        Directory.Exists(PackageFolder)
            ? Directory.GetFiles(PackageFolder, "FrameBridge-*-aarch64.AppImage").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    // The version in the package's name, FrameBridge-<version>-aarch64.AppImage.
    public static Version? PackageVersion()
    {
        var name = Package() is { } path ? Path.GetFileName(path) : null;
        return name != null && Version.TryParse(name["FrameBridge-".Length..^"-aarch64.AppImage".Length], out var version)
            ? version
            : null;
    }

    string Tool(string name)
    {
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
                Say(data);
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
