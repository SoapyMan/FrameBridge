using System.Reflection;
using StbTrueTypeSharp;

namespace FrameBridge;

readonly record struct Rgb(byte R, byte G, byte B);

static class RgbaPainting
{
    // `color` over what is there, whose own alpha isn't multiplied in.
    public static void Blend(this RgbaImage picture, int x, int y, Rgb color, float cover)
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

// One of the fonts within this program, at one size.
sealed class TextFont
{
    readonly StbTrueType.stbtt_fontinfo font_;
    readonly float scale_;
    readonly int ascent_;
    public int Height { get; }

    // `size`: of the em in pixels, as other programs mean it.
    public unsafe TextFont(string resource, int size)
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

    public void Draw(RgbaImage picture, string text, int left, int top, Rgb color)
    {
        foreach (var (glyph, start, _) in Place(text))
        {
            DrawGlyph(picture, glyph, left + start, top + ascent_, color);
        }
    }

    unsafe void DrawGlyph(RgbaImage picture, int glyph, float x, int baseline, Rgb color)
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
            picture.Blend(whole + x0 + i % width, baseline + y0 + i / width, color, cover[i] / 255f);
        }
    }
}
