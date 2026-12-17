namespace FrameBridge;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--indicator-preview")
        {
            // Draws the capture banner into a PNG and exits: for checking its
            // look without touching a running helper.
            ApplicationConfiguration.Initialize();
            Ui.Load(args.Length > 2 ? args[2] : "");
            using var preview = new CaptureIndicator();
            preview.ShowCapturing("Ctrl+Alt+F12", true);
            using var image = new Bitmap(preview.Width, preview.Height);
            preview.DrawToBitmap(image, new Rectangle(Point.Empty, preview.Size));
            image.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        using var single = new Mutex(true, @"Local\FrameBridge.SingleInstance", out var first);
        if (!first)
        {
            return; // already running in the tray
        }
        ApplicationConfiguration.Initialize();
        // Events from the link and the hook are posted to this thread.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Log.Write("FrameBridge started");
        Autostart.MigrateFromFkRemote();
        Application.Run(new TrayApp());
        Log.Write("FrameBridge stopped");
    }
}
