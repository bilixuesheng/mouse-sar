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
/// <item>a soft drop shadow (a real blur of the cursor's alpha) and, like Codex, a wide soft (Gaussian) halo of the glow
/// colour centred on the cursor;</item>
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
            using var edge = new Pen(Rgb(v.EdgeRgb), CursorArt.EdgeWidth) { LineJoin = LineJoin.Round };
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

        // 3. Shadow from the cursor's alpha; the halo is round, centred on the arrow (rotated and scaled with it).
        for (var i = 0; i < _alpha.Length; i++) _alpha[i] = image[i * 4 + 3] / 255f;
        Blur(_alpha, _shadow, (int)(3 * dpi));
        var shadowDrop = (int)Math.Round(2 * dpi);
        var (sin, cos) = Math.SinCos(v.Angle * Math.PI / 180);
        var centre = (X: CursorArt.GlowCentre.X * unit * v.Scale, Y: CursorArt.GlowCentre.Y * unit * v.Scale);
        var haloX = (float)(origin + centre.X * cos - centre.Y * sin);
        var haloY = (float)(origin + centre.X * sin + centre.Y * cos);
        var falloff = CursorArt.GlowFalloff;
        var toIndex = (falloff.Length - 1) / (CursorArt.GlowReach * unit * CursorArt.GlowReach * unit);
        for (var y = 0; y < height; y++)
        {
            var dy2 = (y - haloY) * (y - haloY);
            for (var x = 0; x < width; x++)
            {
                var index = ((x - haloX) * (x - haloX) + dy2) * toIndex;
                _glow[y * width + x] = index < falloff.Length ? falloff[(int)index] : 0;
            }
        }
        var glow = Rgb(v.GlowRgb);
        var glowStrength = Math.Clamp(v.GlowStrength, 0, 100) / 100f;
        var target = (byte*)destination;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                var shadowAlpha = y >= shadowDrop ? _shadow[i - shadowDrop * width] * 0.34f : 0f;
                var glowAlpha = _glow[i] * glowStrength * CursorArt.GlowPeak;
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

    /// <summary>
    /// Motion blur: a smooth streak behind the cursor, made of one faded copy per pixel or so of the distance it covered
    /// during the exposure (blur points back along the motion), with the cursor itself sharp and opaque on top.
    /// </summary>
    private byte[] MotionBlur(double blurX, double blurY)
    {
        var length = Math.Sqrt(blurX * blurX + blurY * blurY);
        if (length < 1.5) return _crisp;

        // Only the cursor's own pixels need copying.
        int minX = _width, minY = _height, maxX = -1, maxY = -1;
        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                if (_crisp[(y * _width + x) * 4 + 3] == 0) continue;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
        }
        if (maxX < 0) return _crisp;

        Array.Clear(_accumulator);
        // Exactly one copy per pixel along the longer axis: any other spacing, rounded to whole pixels, leaves stripes.
        var samples = Math.Max(2, (int)Math.Round(Math.Max(Math.Abs(blurX), Math.Abs(blurY))));
        float totalWeight = 0;
        for (var k = 1; k <= samples; k++)
        {
            var t = k / (float)samples; // 0 = now, 1 = a full exposure ago
            var weight = MathF.Pow(1 - t, 1.4f);
            totalWeight += weight;
            var (dx, dy) = ((int)Math.Round(-blurX * t), (int)Math.Round(-blurY * t));
            for (var y = minY; y <= maxY; y++)
            {
                var ty = y + dy;
                if (ty < 0 || ty >= _height) continue;
                for (var x = minX; x <= maxX; x++)
                {
                    var tx = x + dx;
                    if (tx < 0 || tx >= _width) continue;
                    var from = (y * _width + x) * 4;
                    if (_crisp[from + 3] == 0) continue;
                    var to = (ty * _width + tx) * 4;
                    _accumulator[to] += _crisp[from] * weight;
                    _accumulator[to + 1] += _crisp[from + 1] * weight;
                    _accumulator[to + 2] += _crisp[from + 2] * weight;
                    _accumulator[to + 3] += _crisp[from + 3] * weight;
                }
            }
        }
        // The streak at about half strength, with the sharp cursor over it (premultiplied "over").
        var streakScale = 0.55f / totalWeight * Math.Min(samples / 4f, 6f);
        for (var i = 0; i < _moving.Length; i += 4)
        {
            var under = 1 - _crisp[i + 3] / 255f;
            for (var c = 0; c < 4; c++)
                _moving[i + c] = (byte)Math.Min(255f, _crisp[i + c] + Math.Min(255f, _accumulator[i + c] * streakScale) * under);
        }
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
