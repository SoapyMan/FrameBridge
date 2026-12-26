using System.Drawing.Imaging;

namespace FrameBridge;

// HeadsetIcon as a Windows tray icon.
static class TrayIcon
{
    // Kept once drawn: an icon made from a handle doesn't free it, and there
    // are only so many looks.
    static readonly Dictionary<(Rgb Shell, int Percent, Rgb Text, int Size), Icon> Icons = new();

    // In the tray's own size, so that Windows scales nothing.
    public static Icon Get(Rgb shell, Battery? battery, int lowPercent = 20, int veryLowPercent = 10)
    {
        var (percent, text) = Look(battery, lowPercent, veryLowPercent);
        var look = (shell, percent, text, SystemInformation.SmallIconSize.Width);
        if (!Icons.TryGetValue(look, out var icon))
        {
            using var picture = Draw(shell, percent, text, look.Width);
            Icons[look] = icon = Icon.FromHandle(picture.GetHicon());
        }
        return icon;
    }

    static (int Percent, Rgb Text) Look(Battery? battery, int lowPercent, int veryLowPercent) =>
        battery is { } known ? (known.Percent, HeadsetIcon.TextColor(known, lowPercent, veryLowPercent)) : (-1, default);

    // For --icon-preview: any size, not kept.
    public static Bitmap Preview(Rgb shell, Battery? battery, int size)
    {
        var (percent, text) = Look(battery, 20, 10);
        return Draw(shell, percent, text, size);
    }

    static Bitmap Draw(Rgb shell, int percent, Rgb text, int size)
    {
        var pixels = HeadsetIcon.Render(shell, percent, text, size).Pixels;
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        for (var i = 0; i < size * size; ++i)
        {
            var pixel = pixels.AsSpan(i * 4, 4);
            bitmap.SetPixel(i % size, i / size, Color.FromArgb(pixel[3], pixel[0], pixel[1], pixel[2]));
        }
        return bitmap;
    }
}
