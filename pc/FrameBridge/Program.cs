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
            var (title, detail) = Bridge.CapturingText("Ctrl+Alt+F12", true, "");
            preview.ShowCapturing(title, detail);
            using var image = new Bitmap(preview.Width, preview.Height);
            preview.DrawToBitmap(image, new Rectangle(Point.Empty, preview.Size));
            image.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        if (args.Length >= 2 && args[0] == "--settings-preview")
        {
            // The settings window into a PNG, as --indicator-preview does.
            ApplicationConfiguration.Initialize();
            Ui.Load(args.Length > 2 ? args[2] : "");
            using var window = new SettingsWindow(new PreviewSettingsActions(new Settings { Host = "192.168.1.20", FrameName = "frame" }));
            window.Show();
            Application.DoEvents();
            using var image = new Bitmap(window.Width, window.Height);
            window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
            image.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
            var (title, detail) = Bridge.CapturingText("Ctrl+Alt+F12", true, "RU");
            var picture = VrBanner.Render(title, detail, BannerKind.Capture);
            using var banner = new Bitmap(picture.Width, picture.Height);
            for (var i = 0; i < picture.Pixels.Length; i += 4)
            {
                var pixel = picture.Pixels.AsSpan(i, 4);
                banner.SetPixel(i / 4 % picture.Width, i / 4 / picture.Width, Color.FromArgb(pixel[3], pixel[0], pixel[1], pixel[2]));
            }
            banner.Save(Path.ChangeExtension(args[1], ".vr.png"), System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        if (args.Length == 2 && args[0] == "--icon-preview")
        {
            // The tray icon's looks into a PNG, on a dark and a light taskbar:
            // each tray size as it is, and enlarged.
            Battery?[] levels =
            {
                null, new(100, BatteryState.Discharging, false), new(64, BatteryState.Discharging, false),
                new(20, BatteryState.Discharging, false), new(8, BatteryState.Discharging, false),
                new(37, BatteryState.Charging, true), new(100, BatteryState.Full, true),
            };
            Rgb[] shells = { HeadsetIcon.Offline, HeadsetIcon.Online, HeadsetIcon.Capturing };
            int[] sizes = { 16, 20, 24, 32 };
            using var sheet = new Bitmap(levels.Length * 110, sizes.Length * shells.Length * 70);
            using var g = Graphics.FromImage(sheet);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            for (var row = 0; row < sizes.Length * shells.Length; ++row)
            {
                using var taskbar = new SolidBrush(row % 3 == 2 ? Color.FromArgb(235, 235, 238) : Color.FromArgb(30, 30, 34));
                g.FillRectangle(taskbar, 0, row * 70, sheet.Width, 70);
                for (var column = 0; column < levels.Length; ++column)
                {
                    var size = sizes[row / 3];
                    using var icon = TrayIcon.Preview(shells[row % 3], levels[column], size);
                    g.DrawImage(icon, column * 110 + 4, row * 70 + 3, 64, 64);
                    g.DrawImage(icon, column * 110 + 73, row * 70 + 20, size, size);
                }
            }
            sheet.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        if (args.Length == 1 && args[0] == "--remove-from-frame")
        {
            Environment.Exit(FrameRemoval.Run());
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
        Application.Run(new TrayApp());
        Log.Write("FrameBridge stopped");
    }
}
