using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FrameBridge;

// A banner on the screen the mouse is on, shown for as long as the Frame
// holds the keyboard, so typing on the PC never seems to vanish. It never
// takes focus or clicks: the mouse passes through it to whatever is below.
// Brief messages ("keyboard back on the PC") use the same banner.
sealed class CaptureIndicator : Form, IIndicator
{
    const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
              WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    const uint SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

    static readonly Color Accent = Color.FromArgb(240, 130, 20);
    static readonly Color Calm = Color.FromArgb(40, 120, 220);
    static readonly Color Background = Color.FromArgb(32, 33, 36);

    readonly System.Windows.Forms.Timer hide_ = new();
    readonly System.Windows.Forms.Timer keepOnTop_ = new() { Interval = 2000 };
    string title_ = "", detail_ = "";
    Color color_ = Accent;
    bool persistent_;

    public IndicatorPosition Position { get; set; } = IndicatorPosition.TopCenter;

    public CaptureIndicator()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Background;
        Opacity = 0.93;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        hide_.Tick += (_, _) =>
        {
            hide_.Stop();
            if (!persistent_)
            {
                Hide();
            }
        };
        // Other always-on-top windows (a game's, a video player's) can cover
        // it; put it back on top while it is shown.
        keepOnTop_.Tick += (_, _) => BringToTop();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW |
                                  WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return parameters;
        }
    }

    // Stays until Clear() or the next message.
    public void ShowCapturing(string title, string detail)
    {
        persistent_ = true;
        hide_.Stop();
        Present(title, detail, Accent);
    }

    // A banner as a picture for the headset: the same look, at a fixed size
    // that stays sharp at arm's length, rounded corners left transparent.
    // Drawn with GDI+, which keeps the alpha channel that GDI text
    // (TextRenderer) would clear.
    // `calm`: the blue stripe of a passing message, not the orange of capture.
    public static Bitmap RenderForVr(string title, string detail, bool calm)
    {
        const float scale = 2.5f;
        using var titleFont = new Font("Segoe UI Semibold", 13f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var detailFont = new Font("Segoe UI", 9.5f * 4f / 3f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var probe = new Bitmap(1, 1);
        SizeF titleSize, detailSize;
        using (var measure = Graphics.FromImage(probe))
        {
            titleSize = measure.MeasureString(title, titleFont);
            detailSize = measure.MeasureString(detail, detailFont);
        }
        var pad = (int)(16 * scale);
        var stripe = (int)(6 * scale);
        var width = (int)Math.Ceiling(Math.Max(titleSize.Width, detailSize.Width)) + pad * 2 + stripe;
        var height = (int)Math.Ceiling(titleSize.Height + detailSize.Height) + pad;
        var picture = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        using var shape = Rounded(new Rectangle(0, 0, width - 1, height - 1), (int)(10 * scale));
        using (var background = new SolidBrush(Color.FromArgb(240, Background)))
        {
            g.FillPath(background, shape);
        }
        g.SetClip(shape);
        using (var accent = new SolidBrush(calm ? Calm : Accent))
        {
            g.FillRectangle(accent, 0, 0, stripe, height);
        }
        g.ResetClip();
        var left = pad + stripe - (int)(4 * scale);
        using var white = new SolidBrush(Color.White);
        using var grey = new SolidBrush(Color.FromArgb(200, 200, 205));
        g.DrawString(title, titleFont, white, left, pad / 2f);
        g.DrawString(detail, detailFont, grey, left, pad / 2f + titleSize.Height);
        return picture;
    }

    // Windows keeps 32 bpp ARGB as BGRA.
    public static RgbaImage ToRgba(Bitmap picture)
    {
        var pixels = new byte[picture.Width * picture.Height * 4];
        var bits = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height),
                                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[picture.Width * 4];
            for (var y = 0; y < picture.Height; ++y)
            {
                Marshal.Copy(bits.Scan0 + y * bits.Stride, row, 0, row.Length);
                var at = y * row.Length;
                for (var x = 0; x < row.Length; x += 4)
                {
                    pixels[at + x] = row[x + 2];     // R
                    pixels[at + x + 1] = row[x + 1]; // G
                    pixels[at + x + 2] = row[x];     // B
                    pixels[at + x + 3] = row[x + 3]; // A
                }
            }
        }
        finally
        {
            picture.UnlockBits(bits);
        }
        return new RgbaImage(picture.Width, picture.Height, pixels);
    }

    public void ShowMessage(string title, string detail, int milliseconds, bool warning = false)
    {
        persistent_ = false;
        Present(title, detail, warning ? Accent : Calm);
        hide_.Interval = milliseconds;
        hide_.Stop();
        hide_.Start();
    }

    public void Clear()
    {
        persistent_ = false;
        hide_.Stop();
        keepOnTop_.Stop();
        Hide();
    }

    void Present(string title, string detail, Color color)
    {
        title_ = title;
        detail_ = detail;
        color_ = color;
        var scale = DeviceDpi / 96f;
        using var titleFont = TitleFont();
        using var detailFont = DetailFont();
        var titleSize = TextRenderer.MeasureText(title_, titleFont);
        var detailSize = TextRenderer.MeasureText(detail_, detailFont);
        var pad = (int)(16 * scale);
        var width = Math.Max(titleSize.Width, detailSize.Width) + pad * 2 + (int)(6 * scale);
        var height = titleSize.Height + detailSize.Height + pad + (int)(4 * scale);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var margin = (int)(24 * scale);
        var x = Position is IndicatorPosition.TopRight or IndicatorPosition.BottomRight
                    ? area.Right - width - margin
                    : area.Left + (area.Width - width) / 2;
        var y = Position is IndicatorPosition.BottomCenter or IndicatorPosition.BottomRight
                    ? area.Bottom - height - margin
                    : area.Top + margin;
        Bounds = new Rectangle(x, y, width, height);
        using var shape = Rounded(new Rectangle(0, 0, width, height), (int)(10 * scale));
        Region = new Region(shape);
        Invalidate();
        if (!Visible)
        {
            Show();
        }
        BringToTop();
        keepOnTop_.Start();
    }

    void BringToTop()
    {
        if (Visible)
        {
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    Font TitleFont() => new("Segoe UI Semibold", 13f, FontStyle.Regular, GraphicsUnit.Point);
    Font DetailFont() => new("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

    static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var scale = DeviceDpi / 96f;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var stripe = new SolidBrush(color_))
        {
            g.FillRectangle(stripe, 0, 0, (int)(6 * scale), Height);
        }
        using var titleFont = TitleFont();
        using var detailFont = DetailFont();
        var pad = (int)(16 * scale);
        var left = pad + (int)(6 * scale);
        var titleHeight = TextRenderer.MeasureText(title_, titleFont).Height;
        TextRenderer.DrawText(g, title_, titleFont, new Point(left, pad / 2), Color.White);
        TextRenderer.DrawText(g, detail_, detailFont, new Point(left, pad / 2 + titleHeight + (int)(2 * scale)),
                              Color.FromArgb(200, 200, 205));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hide_.Dispose();
            keepOnTop_.Dispose();
        }
        base.Dispose(disposing);
    }
}
