namespace FrameBridge;

// The tray icon's look: a headset seen from the front, whose shell says what
// FrameBridge does. While the Frame's battery is known, its percentage stands
// on the visor; without it the headset is one plain shape. The same on every
// system.
static class HeadsetIcon
{
    public static readonly Rgb Offline = new(150, 150, 150), Online = new(50, 135, 240), Capturing = new(245, 135, 20),
                               Visor = new(22, 23, 27);
    static readonly Rgb Good = new(255, 255, 255), Charging = new(95, 230, 110), Low = new(255, 215, 50), VeryLow = new(255, 95, 85);

    const int Samples = 4; // per pixel, each way

    // The digits are this icon's own, made of seven strokes as on a clock:
    // fonts are drawn for larger sizes and blur at 16 pixels.
    [Flags]
    enum Strokes { Top = 1, TopRight = 2, BottomRight = 4, Bottom = 8, BottomLeft = 16, TopLeft = 32, Middle = 64 }
    static readonly Strokes[] Digits =
    {
        (Strokes)127 ^ Strokes.Middle,
        Strokes.TopRight | Strokes.BottomRight, // and a flag, see Covers
        (Strokes)127 ^ Strokes.TopLeft ^ Strokes.BottomRight,
        (Strokes)127 ^ Strokes.TopLeft ^ Strokes.BottomLeft,
        Strokes.TopLeft | Strokes.TopRight | Strokes.Middle | Strokes.BottomRight,
        (Strokes)127 ^ Strokes.TopRight ^ Strokes.BottomLeft,
        (Strokes)127 ^ Strokes.TopRight,
        Strokes.Top | Strokes.TopRight | Strokes.BottomRight,
        (Strokes)127,
        (Strokes)127 ^ Strokes.BottomLeft,
    };

    public static Rgb TextColor(Battery battery, int lowPercent, int veryLowPercent) =>
        battery.State != BatteryState.Discharging ? Charging
        : battery.Percent <= veryLowPercent ? VeryLow
        : battery.Percent <= lowPercent ? Low
                                        : Good;

    // `text`: the percentage's color; none is drawn when `percent` is below 0.
    public static RgbaImage Render(Rgb shell, int percent, Rgb text, int size)
    {
        var picture = new RgbaImage(size, size, new byte[size * size * 4]);
        var unit = size / 16f;
        var top = MathF.Round(2 * unit);
        var height = MathF.Round(12 * unit);
        var ear = MathF.Max(1, MathF.Round(1.2f * unit));
        Fill(picture, ear, top, size - 2 * ear, height, unit, ear, shell);
        if (percent < 0)
        {
            return picture;
        }
        var rim = MathF.Max(1, MathF.Round(unit));
        Fill(picture, ear + rim, top + rim, size - 2 * (ear + rim), height - 2 * rim, unit, 0, Visor);
        DrawNumber(picture, percent.ToString(), top + height / 2 - 0.6f * unit, (int)(size - 2 * (ear + rim)), unit, text);
        return picture;
    }

    // In the middle of the visor, `room` pixels wide. Strokes and gaps are of
    // whole pixels; only the round corners are not.
    static void DrawNumber(RgbaImage picture, string number, float middle, int room, float unit, Rgb color)
    {
        var size = picture.Width;
        var height = (int)MathF.Round((number.Length > 2 ? 6 : 6.8f) * unit);
        var stroke = Math.Max(1, (int)MathF.Round(height / 6.5f));
        var space = (int)MathF.Round(0.9f * unit);
        var (widths, gap) = Arrange(number, (int)MathF.Round(0.66f * height), space, size);
        for (var width = widths.Max() - 1; width > 2 * stroke && widths.Sum() + gap * (number.Length - 1) > room - 1; --width)
        {
            (widths, gap) = Arrange(number, width, space, size);
        }
        var left = (size - widths.Sum() - gap * (number.Length - 1)) / 2;
        var top = (int)MathF.Round(middle - height / 2f);
        for (var digit = 0; digit < number.Length; ++digit)
        {
            var width = widths[digit];
            for (var i = 0; i < width * height; ++i)
            {
                picture.Blend(left + i % width, top + i / width, color,
                              Cover(i % width, i / width, (x, y) => Covers(number[digit] - '0', x, y, width, height, stroke)));
            }
            left += width + gap;
        }
    }

    // Whether the digit, `width` by `height`, has ink at this point.
    static bool Covers(int digit, float x, float y, int width, int height, int stroke)
    {
        var strokes = Digits[digit];
        if (digit == 1 && x < width - stroke)
        {
            return y >= stroke && y < 2 * stroke; // the flag
        }
        var middle = (height - stroke) / 2;
        var (onLeft, onRight) = (x < stroke, x >= width - stroke);
        // The middle stroke's row belongs to the sides above and below it.
        var (above, below) = (y < middle + stroke, y >= middle);
        var ink = (strokes.HasFlag(Strokes.Top) && y < stroke) ||
                  (strokes.HasFlag(Strokes.Bottom) && y >= height - stroke) ||
                  (strokes.HasFlag(Strokes.Middle) && above && below) ||
                  (strokes.HasFlag(Strokes.TopLeft) && onLeft && above) || (strokes.HasFlag(Strokes.TopRight) && onRight && above) ||
                  (strokes.HasFlag(Strokes.BottomLeft) && onLeft && below) || (strokes.HasFlag(Strokes.BottomRight) && onRight && below);
        // Round where two outer strokes meet.
        var radius = 1.5f * stroke;
        bool Cut(Strokes one, Strokes other, float cornerX, float cornerY)
        {
            var (dx, dy) = (radius - MathF.Abs(x - cornerX), radius - MathF.Abs(y - cornerY));
            return strokes.HasFlag(one | other) && dx > 0 && dy > 0 && dx * dx + dy * dy > radius * radius;
        }
        return ink && !Cut(Strokes.Top, Strokes.TopLeft, 0, 0) && !Cut(Strokes.Top, Strokes.TopRight, width, 0) &&
               !Cut(Strokes.Bottom, Strokes.BottomLeft, 0, height) && !Cut(Strokes.Bottom, Strokes.BottomRight, width, height);
    }

    // How much of the pixel at (x, y) lies within a shape.
    static float Cover(int x, int y, Func<float, float, bool> inside)
    {
        var hits = 0;
        for (var sample = 0; sample < Samples * Samples; ++sample)
        {
            hits += inside(x + (sample % Samples + 0.5f) / Samples, y + (sample / Samples + 0.5f) / Samples) ? 1 : 0;
        }
        return hits / (float)(Samples * Samples);
    }

    // Each digit's width and the gap between them, such that as much is left
    // on one side as on the other.
    static (int[] Widths, int Gap) Arrange(string number, int width, int gap, int size)
    {
        var widths = number.Select(digit => digit == '1' ? (int)MathF.Round(0.6f * width) : width).ToArray();
        gap = Math.Max(1, gap);
        if ((size - widths.Sum() - gap * (number.Length - 1)) % 2 != 0)
        {
            if (number.Length == 2)
            {
                ++gap;
            }
            else
            {
                --widths[0];
            }
        }
        return (widths, gap);
    }

    // A wide visor with round ends and room for the nose below, and the
    // strap's ends at its sides, `ear` wide.
    static void Fill(RgbaImage picture, float left, float top, float width, float height, float unit, float ear, Rgb color)
    {
        var radius = 3.4f * unit;
        var (middle, bottom) = (left + width / 2, top + height);
        static bool InBox(float x, float y, float left, float top, float right, float bottom, float radius)
        {
            var dx = MathF.Max(MathF.Max(left + radius - x, x - (right - radius)), 0);
            var dy = MathF.Max(MathF.Max(top + radius - y, y - (bottom - radius)), 0);
            return dx * dx + dy * dy <= radius * radius;
        }
        bool Inside(float x, float y)
        {
            if (ear > 0 && InBox(x, y, left - ear, top + 3 * unit, left + width + ear, top + 8 * unit, unit))
            {
                return true;
            }
            var near = MathF.Max(0, 1 - MathF.Abs(x - middle) / (3 * unit));
            var nose = 2 * unit * near * near * (3 - 2 * near);
            return InBox(x, y, left, top, left + width, bottom, radius) && y <= bottom - nose;
        }
        for (var i = 0; i < picture.Width * picture.Height; ++i)
        {
            picture.Blend(i % picture.Width, i / picture.Width, color, Cover(i % picture.Width, i / picture.Width, Inside));
        }
    }
}
