namespace FrameBridge;

// Draws a banner for the headset: a title over a line of detail on a dark
// rounded plate with a colored stripe. The same on every system, so with
// fonts of its own.
static class VrBanner
{
    static readonly Rgb Orange = new(240, 130, 20), Green = new(50, 170, 90), Blue = new(40, 120, 220), Plate = new(32, 33, 36),
                          White = new(255, 255, 255), Grey = new(200, 200, 205);
    const float PlateAlpha = 240 / 255f;
    // Of a size that stays sharp at arm's length.
    const int Pad = 40, Stripe = 15, Radius = 25, TextLeft = Pad + Stripe - 6, LineGap = 6;
    // The languages begin a title with it; text fonts lack it, so it is drawn.
    const char KeyboardSign = '⌨';
    const int SignWidth = 32, SignHeight = 22, SignGap = 18;

    static readonly Lazy<TextFont> Title = new(() => new TextFont("font.Roboto-Medium.ttf", 33)),
                               Detail = new(() => new TextFont("font.Roboto-Regular.ttf", 32));

    public static RgbaImage Render(string title, string detail, BannerKind kind)
    {
        var accent = kind switch { BannerKind.Released => Green, BannerKind.Message => Blue, _ => Orange };
        var (large, small) = (Title.Value, Detail.Value);
        var sign = title.StartsWith(KeyboardSign);
        title = title.TrimStart(KeyboardSign, ' ');
        var titleLeft = sign ? SignWidth + SignGap : 0;
        var width = (int)MathF.Ceiling(MathF.Max(titleLeft + large.Width(title), small.Width(detail))) + Pad * 2 + Stripe;
        var height = large.Height + LineGap + small.Height + Pad;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var stripe = x < Stripe;
                var color = stripe ? accent : Plate;
                var at = (y * width + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2]) = (color.R, color.G, color.B);
                pixels[at + 3] = (byte)MathF.Round(255 * Inside(x, y, width, height) * (stripe ? 1 : PlateAlpha));
            }
        }
        var picture = new RgbaImage(width, height, pixels);
        if (sign)
        {
            DrawKeyboard(picture, TextLeft, Pad / 2 + (large.Height - SignHeight) / 2 + 1);
        }
        large.Draw(picture, title, TextLeft + titleLeft, Pad / 2, White);
        small.Draw(picture, detail, TextLeft, Pad / 2 + large.Height + LineGap, Grey);
        return picture;
    }

    // A frame, two rows of keys and the space bar between two more.
    static void DrawKeyboard(RgbaImage picture, int left, int top)
    {
        for (var y = 0; y < SignHeight; ++y)
        {
            for (var x = 0; x < SignWidth; ++x)
            {
                var frame = x < 2 || y < 2 || x >= SignWidth - 2 || y >= SignHeight - 2;
                var (row, column) = ((y - 5) / 5, (x - 5) / 5);
                var key = y >= 5 && y < 18 && (y - 5) % 5 < 3 && x >= 5 && x < 28 &&
                          ((x - 5) % 5 < 3 || (row == 2 && column is > 0 and < 4 && x < 23));
                if (frame || key)
                {
                    picture.Blend(left + x, top + y, White, 1);
                }
            }
        }
    }

    // The characters of `text` that a banner would show as an empty box.
    public static string Missing(string text) =>
        string.Concat(text.Distinct().Where(one => one != KeyboardSign && (!Title.Value.Has(one) || !Detail.Value.Has(one))));

    // How much of a pixel lies within the rounded corners.
    static float Inside(int x, int y, int width, int height)
    {
        var dx = MathF.Max(MathF.Max(Radius - (x + 0.5f), x + 0.5f - (width - Radius)), 0);
        var dy = MathF.Max(MathF.Max(Radius - (y + 0.5f), y + 0.5f - (height - Radius)), 0);
        return Math.Clamp(Radius + 0.5f - MathF.Sqrt(dx * dx + dy * dy), 0, 1);
    }
}
