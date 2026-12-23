using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// Paints one 独立光标 frame into a premultiplied BGRA canvas, hotspot at (<c>origin</c>, <c>origin</c>):
/// <list type="number">
/// <item>the cursor itself (black body, edge colour), scaled by the click animation and tilted around its tip;</item>
/// <item>around it (<see cref="CursorCompositor"/>) its motion streak, a soft drop shadow and, like Codex, a wide soft
/// halo of the glow colour;</item>
/// <item>the device name label, upright and sharp.</item>
/// </list>
/// </summary>
internal sealed class CursorPainter : IDisposable
{
    /// <summary>How far from the hotspot any style reaches, in drawing units.</summary>
    private const float Reach = 1.75f;

    private readonly CursorCompositor _compositor = new();
    private Picture? _tile;
    private Picture? _label;
    private (string Text, float Dpi, int Fill, int Glow, float Strength)? _labelFor;

    /// <param name="unit">Pixels per drawing unit, the user's 光标大小 included.</param>
    public unsafe void Paint(CursorVisual v, nint destination, int width, int height, int origin, float unit, float dpi, double seconds)
    {
        var canvas = new Span<uint>((void*)destination, width * height);
        var strength = Math.Clamp(v.GlowStrength, 0, 100) / 100f;

        var tile = DrawCursor(v, unit, seconds);
        // The halo is round, centred on the arrow (rotated and scaled with it).
        var (sin, cos) = Math.SinCos(v.Angle * Math.PI / 180);
        var centre = (X: CursorArt.GlowCentre.X * unit * v.Scale, Y: CursorArt.GlowCentre.Y * unit * v.Scale);
        var halo = ((float)(origin + centre.X * cos - centre.Y * sin), (float)(origin + centre.X * sin + centre.Y * cos), CursorArt.GlowReach * unit);
        _compositor.Compose(canvas, width, height, tile.Pixels, tile.Width, origin, Streak(v, unit), halo, (v.GlowRgb, strength), dpi);

        if (v.Label is { Length: > 0 } text)
        {
            var label = DrawLabel(text, dpi * (float)v.LabelSize, v.LabelRgb, v.GlowRgb, strength);
            var (x, y) = LabelOffset(unit);
            CursorCompositor.Blend(canvas, width, height, label.Pixels, label.Width, origin + x, origin + y);
        }
    }

    /// <summary>
    /// The canvas a cursor needs: its size, and the distance from its top left corner to the hotspot. Room for the halo
    /// and for the longest streak any way, and for the label.
    /// </summary>
    public (Size Size, int Origin) Measure(CursorVisual v, float unit, float dpi)
    {
        var glow = (CursorArt.GlowReach + 0.5f) * unit;
        var streak = Reach * unit + MaxStreak(unit) + 12 * dpi;
        var origin = (int)Math.Ceiling(Math.Max(glow, streak));
        var (right, bottom) = (origin, origin);
        if (v.Label is { Length: > 0 } text)
        {
            var label = DrawLabel(text, dpi * (float)v.LabelSize, v.LabelRgb, v.GlowRgb, Math.Clamp(v.GlowStrength, 0, 100) / 100f);
            var (x, y) = LabelOffset(unit);
            (right, bottom) = (Math.Max(right, x + label.Width), Math.Max(bottom, y + label.Height));
        }
        return (new Size(origin + right, origin + bottom), origin);
    }

    /// <summary>The motion streak to draw, no longer than fits the cursor's size.</summary>
    private static (double X, double Y) Streak(CursorVisual v, float unit)
    {
        var length = Math.Sqrt(v.BlurX * v.BlurX + v.BlurY * v.BlurY);
        var shorten = Math.Min(1, MaxStreak(unit) / Math.Max(length, 1e-9));
        return (v.BlurX * shorten, v.BlurY * shorten);
    }

    private static double MaxStreak(float unit) => Math.Min(CursorVisual.MaxBlur, CursorVisual.MaxBlurSizes * unit);

    /// <summary>The sharp cursor on its own, hotspot in the middle of a square.</summary>
    private Picture DrawCursor(CursorVisual v, float unit, double seconds)
    {
        var half = (int)Math.Ceiling(Reach * unit) + 1;
        if (_tile?.Width != 2 * half)
        {
            _tile?.Dispose();
            _tile = new Picture(2 * half, 2 * half);
        }
        var g = _tile.Graphics;
        g.ResetTransform();
        g.Clear(Color.Transparent);
        g.TranslateTransform(half, half);
        g.RotateTransform((float)v.Angle);
        g.ScaleTransform(unit * (float)v.Scale, unit * (float)v.Scale);
        using var shape = CursorArt.Shape(v.Style);
        using var body = new SolidBrush(Color.FromArgb(255, 12, 12, 16));
        using var edge = new Pen(Rgb(v.EdgeRgb), CursorArt.EdgeWidth) { LineJoin = LineJoin.Round };
        g.FillPath(body, shape);
        g.DrawPath(edge, shape);
        CursorArt.DrawMarks(g, v.Style, Rgb(v.EdgeRgb), Rgb(v.GlowRgb), seconds);
        g.Flush(FlushIntention.Sync);
        return _tile;
    }

    /// <summary>The label's place, from the hotspot: below and right of the arrow.</summary>
    private static (int X, int Y) LabelOffset(float unit) => ((int)Math.Round(0.72f * unit), (int)Math.Round(0.98f * unit));

    /// <summary>The label on its own; kept until it has to look different.</summary>
    /// <param name="dpi">Pixels per DIP of a label of the normal size.</param>
    private Picture DrawLabel(string text, float dpi, int fillRgb, int glowRgb, float strength)
    {
        if (_label is not null && _labelFor == (text, dpi, fillRgb, glowRgb, strength)) return _label;
        using var font = new Font("Microsoft YaHei UI", 9f * dpi, FontStyle.Bold, GraphicsUnit.Point);
        SizeF size;
        using (var probe = new Picture(1, 1)) size = probe.Graphics.MeasureString(text, font);
        var edge = 1.2f * dpi;
        var rect = new RectangleF(edge, edge, size.Width + 14 * dpi, size.Height + 6 * dpi);
        _label?.Dispose();
        _label = new Picture((int)Math.Ceiling(rect.Right + edge), (int)Math.Ceiling(rect.Bottom + edge));
        _labelFor = (text, dpi, fillRgb, glowRgb, strength);

        var g = _label.Graphics;
        using var pill = new GraphicsPath();
        var r = rect.Height;
        pill.AddArc(rect.X, rect.Y, r, r, 90, 180);
        pill.AddArc(rect.Right - r, rect.Y, r, r, 270, 180);
        pill.CloseFigure();
        using var background = new SolidBrush(Color.FromArgb(225, Rgb(fillRgb)));
        using var border = new Pen(Color.FromArgb((int)(255 * Math.Max(0.4f, strength)), Rgb(glowRgb)), edge);
        // Dark letters on a light label. The phone's preview (CursorDrawing.kt) decides alike.
        var brightness = (299 * (fillRgb >> 16 & 0xFF) + 587 * (fillRgb >> 8 & 0xFF) + 114 * (fillRgb & 0xFF)) / 1000;
        using var ink = new SolidBrush(brightness > 150 ? Rgb(CursorLabel.DefaultFill) : Color.White);
        g.FillPath(background, pill);
        g.DrawPath(border, pill);
        g.DrawString(text, font, ink, rect.X + 7 * dpi, rect.Y + 3 * dpi);
        g.Flush(FlushIntention.Sync);
        return _label;
    }

    private static Color Rgb(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

    public void Dispose()
    {
        _tile?.Dispose();
        _label?.Dispose();
    }

    /// <summary>A premultiplied BGRA bitmap GDI+ can draw on and whose pixels can be read directly.</summary>
    private sealed class Picture : IDisposable
    {
        private readonly uint[] _pixels;
        private readonly Bitmap _bitmap;

        public Picture(int width, int height)
        {
            (Width, Height) = (width, height);
            _pixels = GC.AllocateArray<uint>(width * height, pinned: true);
            _bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, 0));
            Graphics = Graphics.FromImage(_bitmap);
            Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public int Width { get; }
        public int Height { get; }
        public Graphics Graphics { get; }
        public ReadOnlySpan<uint> Pixels => _pixels;

        public void Dispose()
        {
            Graphics.Dispose();
            _bitmap.Dispose();
        }
    }
}
