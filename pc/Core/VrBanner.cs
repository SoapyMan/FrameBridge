using System.Reflection;
using StbTrueTypeSharp;

namespace FrameBridge;

// Draws a banner for the headset: a title over a line of detail on a dark
// rounded plate with a colored stripe. The same on every system, so with
// fonts of its own.
static class VrBanner
{
    readonly record struct Color(byte R, byte G, byte B);
    static readonly Color Orange = new(240, 130, 20), Green = new(50, 170, 90), Blue = new(40, 120, 220), Plate = new(32, 33, 36),
                          White = new(255, 255, 255), Grey = new(200, 200, 205);
    const float PlateAlpha = 240 / 255f;
    // Of a size that stays sharp at arm's length.
    const int Pad = 40, Stripe = 15, Radius = 25, TextLeft = Pad + Stripe - 6, LineGap = 6;
    // The languages begin a title with it; text fonts lack it, so it is drawn.
    const char KeyboardSign = '⌨';
    const int SignWidth = 32, SignHeight = 22, SignGap = 18;

    static readonly Lazy<Font> Title = new(() => new Font("font.Roboto-Medium.ttf", 33)),
                               Detail = new(() => new Font("font.Roboto-Regular.ttf", 32));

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
                    Blend(picture, left + x, top + y, White, 1);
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

    // One of the fonts within this program, at one size.
    sealed class Font
    {
        readonly StbTrueType.stbtt_fontinfo font_;
        readonly float scale_;
        readonly int ascent_;
        public int Height { get; }

        // `size`: of the em in pixels, as other programs mean it.
        public unsafe Font(string resource, int size)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!;
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            font_ = StbTrueType.CreateFont(data, 0) ?? throw new InvalidOperationException("bad font " + resource);
            scale_ = StbTrueType.stbtt_ScaleForMappingEmToPixels(font_, size);
            int ascent, descent, gap;
            StbTrueType.stbtt_GetFontVMetrics(font_, &ascent, &descent, &gap);
            ascent_ = (int)MathF.Ceiling(ascent * scale_);
            Height = ascent_ + (int)MathF.Ceiling((gap - descent) * scale_);
        }

        public bool Has(char one) => StbTrueType.stbtt_FindGlyphIndex(font_, one) != 0;

        public float Width(string text)
        {
            var width = 0f;
            foreach (var (_, _, end) in Place(text))
            {
                width = end;
            }
            return width;
        }

        // Each character's glyph, where it starts and where the next one does.
        IEnumerable<(int Glyph, float Start, float End)> Place(string text)
        {
            var (at, before) = (0f, 0);
            foreach (var rune in text.EnumerateRunes())
            {
                var glyph = StbTrueType.stbtt_FindGlyphIndex(font_, rune.Value);
                if (before != 0)
                {
                    at += StbTrueType.stbtt_GetGlyphKernAdvance(font_, before, glyph) * scale_;
                }
                var end = at + Advance(glyph);
                yield return (glyph, at, end);
                (at, before) = (end, glyph);
            }
        }

        unsafe float Advance(int glyph)
        {
            int advance, bearing;
            StbTrueType.stbtt_GetGlyphHMetrics(font_, glyph, &advance, &bearing);
            return advance * scale_;
        }

        public void Draw(RgbaImage picture, string text, int left, int top, Color color)
        {
            foreach (var (glyph, start, _) in Place(text))
            {
                DrawGlyph(picture, glyph, left + start, top + ascent_, color);
            }
        }

        unsafe void DrawGlyph(RgbaImage picture, int glyph, float x, int baseline, Color color)
        {
            var whole = (int)MathF.Floor(x);
            var part = x - whole;
            int x0, y0, x1, y1;
            StbTrueType.stbtt_GetGlyphBitmapBoxSubpixel(font_, glyph, scale_, scale_, part, 0, &x0, &y0, &x1, &y1);
            var (width, height) = (x1 - x0, y1 - y0);
            if (width <= 0 || height <= 0)
            {
                return; // a space
            }
            var cover = new byte[width * height];
            fixed (byte* bits = cover)
            {
                StbTrueType.stbtt_MakeGlyphBitmapSubpixel(font_, bits, width, height, width, scale_, scale_, part, 0, glyph);
            }
            for (var i = 0; i < cover.Length; ++i)
            {
                Blend(picture, whole + x0 + i % width, baseline + y0 + i / width, color, cover[i] / 255f);
            }
        }
    }

    // `color` over what is there, whose own alpha isn't multiplied in.
    static void Blend(RgbaImage picture, int x, int y, Color color, float cover)
    {
        if (cover == 0 || x < 0 || y < 0 || x >= picture.Width || y >= picture.Height)
        {
            return;
        }
        var pixel = picture.Pixels.AsSpan((y * picture.Width + x) * 4, 4);
        var below = pixel[3] / 255f * (1 - cover);
        var alpha = cover + below;
        byte Mix(byte over, byte under) => (byte)MathF.Round((over * cover + under * below) / alpha);
        (pixel[0], pixel[1], pixel[2]) = (Mix(color.R, pixel[0]), Mix(color.G, pixel[1]), Mix(color.B, pixel[2]));
        pixel[3] = (byte)MathF.Round(alpha * 255);
    }
}
