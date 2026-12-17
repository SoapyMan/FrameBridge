namespace FkRemote;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--indicator-preview")
        {
            // Draws the capture banner into a PNG and exits: for checking its
            // look without touching a running helper.
            ApplicationConfiguration.Initialize();
            using var preview = new CaptureIndicator();
            preview.ShowCapturing("Ctrl+Alt+F12", true);
            using var image = new Bitmap(preview.Width, preview.Height);
            preview.DrawToBitmap(image, new Rectangle(Point.Empty, preview.Size));
            image.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        using var single = new Mutex(true, @"Local\FkRemote.SingleInstance", out var first);
        if (!first)
        {
            return; // already running in the tray
        }
        ApplicationConfiguration.Initialize();
        // Events from the link and the hook are posted to this thread.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Log.Write("FK Remote started");
        Application.Run(new TrayApp());
        Log.Write("FK Remote stopped");
    }
}
