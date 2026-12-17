namespace FrameBridge;

// Asks for the Frame's address: shown at start while none is set, and from
// the menu. Returns the trimmed address, or null when cancelled.
static class AddressDialog
{
    public static string? Ask(string current)
    {
        using var form = new Form
        {
            Text = Ui.T("address.title"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = true,
            TopMost = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
        };
        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        var prompt = new Label { Text = Ui.T("address.prompt"), AutoSize = true, MaximumSize = new Size(360, 0) };
        var address = new TextBox { Text = current, Width = 360 };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        var ok = new Button { Text = Ui.T("address.ok"), DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = Ui.T("address.cancel"), DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(prompt);
        layout.Controls.Add(address);
        layout.Controls.Add(buttons);
        form.Controls.Add(layout);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog() == DialogResult.OK && address.Text.Trim().Length > 0 ? address.Text.Trim() : null;
    }
}
