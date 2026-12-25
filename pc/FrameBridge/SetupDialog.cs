using System.Diagnostics;

namespace FrameBridge;

// The window of FrameSetup: the address, the four steps with their states and
// the buttons.
sealed class SetupDialog : Form, ISetupView
{
    sealed class Step
    {
        public readonly Label Mark = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 12, FontStyle.Bold), Width = 24 };
        public readonly Label Title = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
        public readonly Label Detail = new() { AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText };
    }

    readonly FrameSetup setup_;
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
    readonly Button start_ = new() { AutoSize = true };
    readonly Button reinstall_ = new() { AutoSize = true };
    readonly Button check_ = new() { AutoSize = true };
    readonly Button close_ = new() { AutoSize = true, DialogResult = DialogResult.Cancel };

    public SetupDialog(Settings settings, AgentLink link)
    {
        setup_ = new FrameSetup(settings, link, this);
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
        start_.Text = Ui.T("setup.start");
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
            Show(step, SetupMark.Unknown, "");
        }
        layout.Controls.Add(steps);
        layout.Controls.Add(details_);
        layout.Controls.Add(log_);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(close_);
        buttons.Controls.Add(check_);
        buttons.Controls.Add(reinstall_);
        buttons.Controls.Add(start_);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = start_;
        CancelButton = close_;

        details_.LinkClicked += (_, _) => log_.Visible = !log_.Visible;
        start_.Click += async (_, _) => await setup_.SetUp();
        reinstall_.Click += async (_, _) => await setup_.Reinstall();
        check_.Click += async (_, _) => await setup_.Check();
        installSsh_.Click += async (_, _) => await setup_.InstallSsh();
        find_.Click += async (_, _) => await setup_.Find();
        FormClosed += (_, _) => setup_.Dispose();
        Shown += async (_, _) => await setup_.Begin();
        ShowButtons();
    }

    // The link should reconnect.
    public bool Changed => setup_.Changed;

    static void Show(Step step, SetupMark mark, string detail)
    {
        (step.Mark.Text, step.Mark.ForeColor) = mark switch
        {
            SetupMark.Ok => ("✓", Color.FromArgb(30, 140, 60)),
            SetupMark.Warn => ("!", Color.FromArgb(220, 130, 0)),
            SetupMark.Bad => ("✗", Color.FromArgb(200, 40, 40)),
            SetupMark.Busy => ("…", SystemColors.GrayText),
            _ => ("•", SystemColors.GrayText),
        };
        step.Detail.Text = detail;
    }

    // --- ISetupView --------------------------------------------------------------

    public string Address { get => address_.Text; set => address_.Text = value; }
    public string User { get => user_.Text; set => user_.Text = value; }
    public void FocusAddress() => address_.Focus();

    public void Show(SetupStep step, SetupMark mark, string detail) => OnUi(() => Show(step switch
    {
        SetupStep.Ssh => ssh_,
        SetupStep.Login => login_,
        SetupStep.Install => install_,
        _ => connection_,
    }, mark, detail));

    public void Say(string line) => OnUi(() => log_.AppendText(line + Environment.NewLine));

    void OnUi(Action action)
    {
        if (IsDisposed)
        {
            return;
        }
        if (InvokeRequired)
        {
            BeginInvoke(() => OnUi(action));
            return;
        }
        action();
    }

    void ISetupView.Update() => OnUi(ShowButtons);

    void ShowButtons()
    {
        foreach (var control in new Control[] { start_, check_, address_, user_, installSsh_, find_, close_ })
        {
            control.Enabled = !setup_.Busy;
        }
        reinstall_.Enabled = setup_.CanReinstall;
    }

    public bool Confirm(string text) =>
        MessageBox.Show(this, text, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK;

    public bool Ask(string text) =>
        MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    public void Choose(IReadOnlyList<FrameDiscovery.Found> frames, Func<FrameDiscovery.Found, Task> use)
    {
        var menu = new ContextMenuStrip();
        foreach (var frame in frames)
        {
            menu.Items.Add($"{frame.Name} ({frame.Address})", null, async (_, _) => await use(frame));
        }
        menu.Show(find_, new Point(0, find_.Height));
    }

    public void OfferSshInstall(bool offered) => installSsh_.Visible = offered;

    // Adds Windows' own OpenSSH client (an optional feature). Windows asks
    // for administrator rights itself.
    public async Task InstallSshAsync()
    {
        var info = new ProcessStartInfo("powershell.exe",
            "-NoProfile -Command \"Add-WindowsCapability -Online -Name OpenSSH.Client~~~~0.0.1.0\"")
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        try
        {
            using var process = Process.Start(info)!;
            await process.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Declined at the Windows prompt.
        }
    }

    // In a console window of its own: this program has none to share.
    public async Task RunInConsoleAsync(string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = false };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info)!;
        await process.WaitForExitAsync();
    }
}
