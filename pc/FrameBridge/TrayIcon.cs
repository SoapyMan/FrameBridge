using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FrameBridge;

// The tray icon: a headset seen from the front, whose shell says what
// FrameBridge does. While the Frame's battery is known, its percentage
// stands on the visor; without it the headset is one plain shape.
static class TrayIcon
{
    public static readonly Color Offline = Color.FromArgb(150, 150, 150);
    public static readonly Color Online = Color.FromArgb(50, 135, 240);
    public static readonly Color Capturing = Color.FromArgb(245, 135, 20);

    static readonly Color Visor = Color.FromArgb(22, 23, 27);
    static readonly Color Good = Color.White;
    static readonly Color Charging = Color.FromArgb(95, 230, 110);
    static readonly Color Low = Color.FromArgb(255, 215, 50);
    static readonly Color VeryLow = Color.FromArgb(255, 95, 85);

    // Digits for the smallest icons, where a font turns to mush: 7 rows,
    // the leftmost pixel in the highest of `width` bits.
    static readonly (int Width, int[] Rows)[] Digits =
    {
        (5, new[] { 0b01110, 0b11011, 0b11011, 0b11011, 0b11011, 0b11011, 0b01110 }),
        (3, new[] { 0b011, 0b111, 0b011, 0b011, 0b011, 0b011, 0b011 }),
        (5, new[] { 0b01110, 0b11011, 0b00011, 0b00110, 0b01100, 0b11000, 0b11111 }),
        (5, new[] { 0b11110, 0b00011, 0b00011, 0b01110, 0b00011, 0b00011, 0b11110 }),
        (5, new[] { 0b00110, 0b01110, 0b10110, 0b10110, 0b11111, 0b00110, 0b00110 }),
        (5, new[] { 0b11111, 0b11000, 0b11110, 0b00011, 0b00011, 0b11011, 0b01110 }),
        (5, new[] { 0b01110, 0b11000, 0b11110, 0b11011, 0b11011, 0b11011, 0b01110 }),
        (5, new[] { 0b11111, 0b00011, 0b00110, 0b00110, 0b01100, 0b01100, 0b01100 }),
        (5, new[] { 0b01110, 0b11011, 0b11011, 0b01110, 0b11011, 0b11011, 0b01110 }),
        (5, new[] { 0b01110, 0b11011, 0b11011, 0b11011, 0b01111, 0b00011, 0b01110 }),
    };

    static readonly (int Width, int[] Rows) NarrowZero =
        (4, new[] { 0b0110, 0b1001, 0b1001, 0b1001, 0b1001, 0b1001, 0b0110 }); // three digits: "100"

    // Kept once drawn: an icon made from a handle doesn't free it, and there
    // are only so many looks.
    static readonly Dictionary<(Color Shell, int Percent, Color Text, int Size), Icon> Icons = new();

    // In the tray's own size, so that Windows scales nothing.
    public static Icon Get(Color shell, Battery? battery, int lowPercent = 20, int veryLowPercent = 10)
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

    static (int Percent, Color Text) Look(Battery? battery, int lowPercent, int veryLowPercent) =>
        battery is not { } known ? (-1, Color.Empty)
        : (known.Percent, known.State != BatteryState.Discharging ? Charging
                          : known.Percent <= veryLowPercent ? VeryLow
                          : known.Percent <= lowPercent ? Low
                                                         : Good);

    // For --icon-preview: any size, not kept.
    public static Bitmap Preview(Color shell, Battery? battery, int size)
    {
        var (percent, text) = Look(battery, 20, 10);
        return Draw(shell, percent, text, size);
    }

    static Bitmap Draw(Color shell, int percent, Color text, int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half; // whole numbers are pixel edges
        var unit = size / 16f;
        var top = (float)Math.Floor(1.5f * unit);
        var height = (float)Math.Round(13 * unit);
        using (var path = Goggles(0, top, size, height, unit))
        using (var brush = new SolidBrush(shell))
        {
            g.FillPath(brush, path);
        }
        if (percent < 0)
        {
            return bitmap;
        }
        var rim = Math.Max(1, (float)Math.Round(unit));
        using (var path = Goggles(rim, top + rim, size - 2 * rim, height - 2 * rim, unit))
        using (var brush = new SolidBrush(Visor))
        {
            g.FillPath(brush, path);
        }
        var number = percent.ToString();
        using var ink = new SolidBrush(text);
        if (size < 20)
        {
            var glyphs = number.Select(digit => number.Length > 2 && digit == '0' ? NarrowZero : Digits[digit - '0']).ToArray();
            var x = (size - glyphs.Sum(glyph => glyph.Width) - (glyphs.Length - 1)) / 2;
            var y = (size - 7) / 2 - 1;
            g.SmoothingMode = SmoothingMode.None;
            foreach (var (width, rows) in glyphs)
            {
                for (var row = 0; row < rows.Length; ++row)
                {
                    for (var column = 0; column < width; ++column)
                    {
                        if ((rows[row] >> (width - 1 - column) & 1) != 0)
                        {
                            g.FillRectangle(ink, x + column, y + row, 1, 1);
                        }
                    }
                }
                x += width + 1;
            }
            return bitmap;
        }
        using var font = new Font("Segoe UI", (number.Length > 2 ? 7.6f : 10f) * unit, FontStyle.Bold, GraphicsUnit.Pixel);
        using var centred = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        g.DrawString(number, font, ink, new RectangleF(0, 0, size, size - 1.2f * unit), centred);
        return bitmap;
    }

    // A wide visor with round ends and room for the nose below.
    static GraphicsPath Goggles(float x, float y, float width, float height, float unit)
    {
        var path = new GraphicsPath();
        var round = Math.Min(height, 9 * unit);
        var middle = x + width / 2;
        var bottom = y + height;
        path.AddArc(x, y, round, round, 180, 90);
        path.AddArc(x + width - round, y, round, round, 270, 90);
        path.AddArc(x + width - round, bottom - round, round, round, 0, 90);
        path.AddBezier(middle + 3 * unit, bottom, middle + 1.5f * unit, bottom, middle + 1.5f * unit, bottom - 2 * unit, middle, bottom - 2 * unit);
        path.AddBezier(middle, bottom - 2 * unit, middle - 1.5f * unit, bottom - 2 * unit, middle - 1.5f * unit, bottom, middle - 3 * unit, bottom);
        path.AddArc(x, bottom - round, round, round, 90, 90);
        path.CloseFigure();
        return path;
    }
}
