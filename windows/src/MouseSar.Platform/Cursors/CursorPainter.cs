using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// Paints one 独立光标 frame into a premultiplied BGRA canvas, hotspot at (<c>origin</c>, <c>origin</c>):
/// <list type="number">
/// <item>the cursor itself (black body, edge colour), scaled by the click animation and tilted around its tip;</item>
/// <item>motion blur: the cursor averaged along the distance it travelled during the exposure, so movement reads as
/// one smooth streak, with the newest position kept the strongest;</item>
/// <item>a soft drop shadow and a glow, both real blurs of the (blurred) cursor's alpha;</item>
/// <item>the device name label, upright and sharp.</item>
/// </list>
/// </summary>
internal sealed class CursorPainter
{
    private const int MotionSamples = 12;

    private int _width, _height;
    private byte[] _crisp = [];
    private float[] _accumulator = [];
    private byte[] _moving = [];
    private float[] _alpha = [], _scratch = [], _shadow = [], _glow = [];

    public unsafe void Paint(CursorVisual v, nint destination, int width, int height, int origin, float unit, float dpi, double seconds)
    {
        Ensure(width, height);

        // 1. The sharp cursor.
        Array.Clear(_crisp);
        var handle = GCHandle.Alloc(_crisp, GCHandleType.Pinned);
        try
        {
            using var bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, handle.AddrOfPinnedObject());
            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(origin, origin);
            g.RotateTransform((float)v.Angle);
            g.ScaleTransform(unit * (float)v.Scale, unit * (float)v.Scale);
            using var shape = CursorArt.Shape(v.Style, seconds);
            using var badge = CursorArt.Badge(v.Style, seconds);
            using var body = new SolidBrush(Color.FromArgb(255, 12, 12, 16));
            using var edge = new Pen(Rgb(v.EdgeRgb), 1.7f * dpi / (unit * (float)v.Scale)) { LineJoin = LineJoin.Round };
            g.FillPath(body, shape);
            g.DrawPath(edge, shape);
            if (badge is not null)
            {
                g.FillPath(body, badge);
                g.DrawPath(edge, badge);
            }
            if (CursorArt.Spinner(v.Style, seconds) is { } spinner)
            {
                using var arc = new Pen(Rgb(v.GlowRgb), 0.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arc, spinner.Ring, spinner.Start, 100);
            }
        }
        finally
        {
            handle.Free();
        }

        // 2. Motion blur.
        var image = MotionBlur(v.BlurX, v.BlurY);

        // 3. Shadow and glow from the cursor's alpha.
        for (var i = 0; i < _alpha.Length; i++) _alpha[i] = image[i * 4 + 3] / 255f;
        Blur(_alpha, _shadow, (int)(3 * dpi));
        Blur(_alpha, _glow, (int)(7 * dpi));
        var shadowDrop = (int)Math.Round(2 * dpi);
        var glow = Rgb(v.GlowRgb);
        var glowStrength = Math.Clamp(v.GlowStrength, 0, 100) / 100f;
        var target = (byte*)destination;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                var shadowAlpha = y >= shadowDrop ? _shadow[i - shadowDrop * width] * 0.42f : 0f;
                var glowAlpha = Math.Min(1f, _glow[i] * 1.8f) * glowStrength * 0.85f;
                // Glow over shadow (premultiplied "over"), then the cursor over both.
                float b = glow.B * glowAlpha, gr = glow.G * glowAlpha, r = glow.R * glowAlpha, a = glowAlpha * 255;
                var keep = 1 - glowAlpha;
                a += shadowAlpha * 255 * keep;
                var top = image[i * 4 + 3] / 255f;
                var under = 1 - top;
                var p = target + i * 4;
                p[0] = (byte)(image[i * 4] + b * under);
                p[1] = (byte)(image[i * 4 + 1] + gr * under);
                p[2] = (byte)(image[i * 4 + 2] + r * under);
                p[3] = (byte)(image[i * 4 + 3] + a * under);
            }
        }

        // 4. The label, upright and sharp, beside the cursor.
        if (v.Label is { Length: > 0 } label)
        {
            using var canvas = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, destination);
            using var g = Graphics.FromImage(canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            DrawLabel(g, label, origin + 0.72f * unit, origin + 0.98f * unit, dpi, glow, glowStrength);
        }
    }

    /// <summary>The cursor averaged over its recent path (blur points back along the motion), newest copy strongest.</summary>
    private byte[] MotionBlur(double blurX, double blurY)
    {
        if (Math.Abs(blurX) < 1.5 && Math.Abs(blurY) < 1.5) return _crisp;
        Array.Clear(_accumulator);
        float totalWeight = 0;
        for (var k = 0; k < MotionSamples; k++)
        {
            var t = k / (float)(MotionSamples - 1); // 0 = now, 1 = a full exposure ago
            var weight = 1 - 0.75f * t;
            var (dx, dy) = ((int)Math.Round(-blurX * t), (int)Math.Round(-blurY * t));
            totalWeight += weight;
            for (var y = Math.Max(0, dy); y < Math.Min(_height, _height + dy); y++)
            {
                var source = (y - dy) * _width;
                var row = y * _width;
                for (var x = Math.Max(0, dx); x < Math.Min(_width, _width + dx); x++)
                {
                    var from = (source + x - dx) * 4;
                    if (_crisp[from + 3] == 0) continue;
                    var to = (row + x) * 4;
                    _accumulator[to] += _crisp[from] * weight;
                    _accumulator[to + 1] += _crisp[from + 1] * weight;
                    _accumulator[to + 2] += _crisp[from + 2] * weight;
                    _accumulator[to + 3] += _crisp[from + 3] * weight;
                }
            }
        }
        // Keep the newest position readable: a third of the sharp cursor on top of the streak.
        for (var i = 0; i < _moving.Length; i++)
            _moving[i] = (byte)Math.Min(255f, _accumulator[i] / totalWeight * 0.7f + _crisp[i] * 0.3f);
        return _moving;
    }

    /// <summary>Three box blurs (horizontal and vertical) of radius r: close to a Gaussian.</summary>
    private void Blur(float[] source, float[] result, int radius)
    {
        Array.Copy(source, result, source.Length);
        if (radius < 1) return;
        for (var pass = 0; pass < 3; pass++)
        {
            BoxBlur(result, _scratch, radius, horizontal: true);
            BoxBlur(_scratch, result, radius, horizontal: false);
        }
    }

    private void BoxBlur(float[] from, float[] to, int r, bool horizontal)
    {
        var (lines, length, stride, step) = horizontal ? (_height, _width, _width, 1) : (_width, _height, 1, _width);
        var scale = 1f / (2 * r + 1);
        for (var line = 0; line < lines; line++)
        {
            var start = line * stride;
            float sum = 0;
            for (var i = -r; i <= r; i++) sum += from[start + Math.Clamp(i, 0, length - 1) * step];
            for (var i = 0; i < length; i++)
            {
                to[start + i * step] = sum * scale;
                sum += from[start + Math.Min(i + r + 1, length - 1) * step] - from[start + Math.Max(i - r, 0) * step];
            }
        }
    }

    private static void DrawLabel(Graphics g, string label, float x, float y, float dpi, Color glow, float strength)
    {
        using var font = new Font("Microsoft YaHei UI", 9f * dpi, FontStyle.Bold, GraphicsUnit.Point);
        var text = g.MeasureString(label, font);
        var rect = new RectangleF(x, y, text.Width + 14 * dpi, text.Height + 6 * dpi);
        using var pill = new GraphicsPath();
        var r = rect.Height;
        pill.AddArc(rect.X, rect.Y, r, r, 90, 180);
        pill.AddArc(rect.Right - r, rect.Y, r, r, 270, 180);
        pill.CloseFigure();
        using var background = new SolidBrush(Color.FromArgb(225, 18, 18, 22));
        using var border = new Pen(Color.FromArgb((int)(255 * Math.Max(0.4f, strength)), glow), 1.2f * dpi);
        using var white = new SolidBrush(Color.White);
        g.FillPath(background, pill);
        g.DrawPath(border, pill);
        g.DrawString(label, font, white, x + 7 * dpi, y + 3 * dpi);
    }

    private static Color Rgb(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

    private void Ensure(int width, int height)
    {
        if (width == _width && height == _height) return;
        (_width, _height) = (width, height);
        _crisp = new byte[width * height * 4];
        _accumulator = new float[width * height * 4];
        _moving = new byte[width * height * 4];
        _alpha = new float[width * height];
        _scratch = new float[width * height];
        _shadow = new float[width * height];
        _glow = new float[width * height];
    }
}
