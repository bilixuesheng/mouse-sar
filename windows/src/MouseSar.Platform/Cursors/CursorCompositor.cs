using System.Numerics;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// The pixel work of one 独立光标 frame: the halo, the shadow, the motion streak and the cursor itself, blended into a
/// premultiplied BGRA canvas. It runs on every display refresh while a cursor moves, so everything but the halo (a table
/// lookup) only touches the small area the cursor and its streak cover.
/// </summary>
internal sealed class CursorCompositor
{
    /// <summary>How much of the cursor's own strength its motion streak has.</summary>
    private const float StreakStrength = 0.6f;

    private const float ShadowStrength = 0.34f;

    // The area being worked on: its size, and one entry per pixel (colours are premultiplied, 0..255).
    private int _width, _height;
    private Vector4[] _image = [];
    private float[] _shadow = [], _scratch = [], _sums = [];
    private Vector4[] _cursor = [];

    // Halo colours by squared distance from its centre, for the glow they were made for.
    private readonly uint[] _halo = new uint[CursorArt.GlowFalloff.Length];
    private (int Rgb, float Strength)? _haloFor;

    /// <param name="canvas">The canvas to fill, <paramref name="width"/> × <paramref name="height"/>.</param>
    /// <param name="tile">The sharp cursor, a premultiplied BGRA square with the hotspot in its middle.</param>
    /// <param name="tileSize">The square's side, an even number of pixels.</param>
    /// <param name="origin">Where on the canvas the hotspot goes, across and down.</param>
    /// <param name="blur">The motion streak: how far the cursor came, in pixels; it trails the other way.</param>
    /// <param name="halo">The halo's centre on the canvas, and its reach in pixels.</param>
    /// <param name="glow">Glow colour (0xRRGGBB) and strength (0..1).</param>
    public void Compose(
        Span<uint> canvas, int width, int height, ReadOnlySpan<uint> tile, int tileSize, int origin, (double X, double Y) blur,
        (float X, float Y, float Reach) halo, (int Rgb, float Strength) glow, float dpi)
    {
        DrawHalo(canvas, width, height, halo, glow);

        // The cursor's own pixels within the tile.
        int left = tileSize, top = tileSize, right = -1, bottom = -1;
        for (var y = 0; y < tileSize; y++)
        {
            var row = tile.Slice(y * tileSize, tileSize);
            var first = row.IndexOfAnyExcept(0u);
            if (first < 0) continue;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOfAnyExcept(0u));
            top = Math.Min(top, y);
            bottom = y;
        }
        if (right < 0) return;
        var (cursorWidth, cursorHeight) = (right - left + 1, bottom - top + 1);
        if (_cursor.Length < cursorWidth * cursorHeight) _cursor = new Vector4[cursorWidth * cursorHeight];
        for (var y = 0; y < cursorHeight; y++)
            for (var x = 0; x < cursorWidth; x++)
                _cursor[y * cursorWidth + x] = Unpack(tile[(top + y) * tileSize + left + x]);

        // The area on the canvas: the cursor, its streak, and room for the shadow around both.
        var (streakX, streakY) = ((int)Math.Round(-blur.X), (int)Math.Round(-blur.Y));
        var radius = Math.Max(1, (int)(3 * dpi));
        var drop = (int)Math.Round(2 * dpi);
        var margin = 3 * radius + drop;
        var areaX = origin - tileSize / 2 + left + Math.Min(0, streakX) - margin;
        var areaY = origin - tileSize / 2 + top + Math.Min(0, streakY) - margin;
        Resize(cursorWidth + Math.Abs(streakX) + 2 * margin, cursorHeight + Math.Abs(streakY) + 2 * margin);

        var atX = margin + Math.Max(0, -streakX);
        var atY = margin + Math.Max(0, -streakY);
        DrawStreak(cursorWidth, cursorHeight, atX, atY, blur);
        for (var y = 0; y < cursorHeight; y++)
        {
            var to = _image.AsSpan((atY + y) * _width + atX, cursorWidth);
            var from = _cursor.AsSpan(y * cursorWidth, cursorWidth);
            for (var x = 0; x < to.Length; x++) to[x] = from[x] + to[x] * (1 - from[x].W / 255);
        }

        var pixels = _width * _height;
        for (var i = 0; i < pixels; i++) _shadow[i] = _image[i].W;
        for (var pass = 0; pass < 3; pass++) // three box blurs are close to a Gaussian
        {
            BlurRows(_shadow, _scratch, radius);
            BlurColumns(_scratch, _shadow, radius);
        }

        // Cursor over halo over shadow.
        for (var y = Math.Max(0, -areaY); y < _height && areaY + y < height; y++)
        {
            for (var x = Math.Max(0, -areaX); x < _width && areaX + x < width; x++)
            {
                ref var pixel = ref canvas[(areaY + y) * width + areaX + x];
                var image = _image[y * _width + x];
                var under = Unpack(pixel);
                if (y >= drop) under.W += _shadow[(y - drop) * _width + x] * ShadowStrength * (1 - under.W / 255);
                pixel = Pack(image + under * (1 - image.W / 255));
            }
        }
    }

    /// <summary>Blends a premultiplied BGRA picture onto the canvas at a point, cutting off what sticks out.</summary>
    public static void Blend(Span<uint> canvas, int width, int height, ReadOnlySpan<uint> picture, int pictureWidth, int left, int top)
    {
        var pictureHeight = picture.Length / Math.Max(1, pictureWidth);
        for (var y = Math.Max(0, -top); y < pictureHeight && top + y < height; y++)
        {
            for (var x = Math.Max(0, -left); x < pictureWidth && left + x < width; x++)
            {
                var over = picture[y * pictureWidth + x];
                if (over == 0) continue;
                ref var pixel = ref canvas[(top + y) * width + left + x];
                var colour = Unpack(over);
                pixel = Pack(colour + Unpack(pixel) * (1 - colour.W / 255));
            }
        }
    }

    private void DrawHalo(Span<uint> canvas, int width, int height, (float X, float Y, float Reach) halo, (int Rgb, float Strength) glow)
    {
        canvas.Clear();
        if (glow.Strength <= 0) return;
        if (_haloFor != glow)
        {
            var colour = new Vector4(glow.Rgb & 0xFF, (glow.Rgb >> 8) & 0xFF, (glow.Rgb >> 16) & 0xFF, 255);
            for (var i = 0; i < _halo.Length; i++) _halo[i] = Pack(colour * (CursorArt.GlowFalloff[i] * glow.Strength * CursorArt.GlowPeak));
            _haloFor = glow;
        }
        var reach2 = halo.Reach * halo.Reach;
        var toIndex = (_halo.Length - 1) / reach2;
        for (var y = 0; y < height; y++)
        {
            var dy2 = (y - halo.Y) * (y - halo.Y);
            if (dy2 >= reach2) continue;
            var half = MathF.Sqrt(reach2 - dy2);
            var from = Math.Max(0, (int)MathF.Ceiling(halo.X - half));
            var to = Math.Min(width - 1, (int)MathF.Floor(halo.X + half));
            var row = canvas.Slice(y * width, width);
            for (var x = from; x <= to; x++)
            {
                var dx = x - halo.X;
                row[x] = _halo[Math.Min((int)((dx * dx + dy2) * toIndex), _halo.Length - 1)];
            }
        }
    }

    /// <summary>
    /// Motion blur: what a camera would catch while the shutter is open, fading toward the past. One copy per pixel along
    /// the longer axis: any other spacing, rounded to whole pixels, leaves stripes.
    /// </summary>
    private void DrawStreak(int cursorWidth, int cursorHeight, int atX, int atY, (double X, double Y) blur)
    {
        var copies = (int)Math.Round(Math.Max(Math.Abs(blur.X), Math.Abs(blur.Y)));
        if (copies < 2) return;
        var weights = new float[copies];
        for (var k = 0; k < copies; k++) weights[k] = 1 - 0.7f * (k + 1f) / copies; // as in the phone's preview
        var share = StreakStrength / weights.Sum();
        for (var k = 0; k < copies; k++)
        {
            var weight = weights[k] * share;
            var t = (k + 1.0) / copies; // 0 = now, 1 = when the shutter opened
            var (dx, dy) = ((int)Math.Round(-blur.X * t), (int)Math.Round(-blur.Y * t));
            for (var y = 0; y < cursorHeight; y++)
            {
                var to = _image.AsSpan((atY + dy + y) * _width + atX + dx, cursorWidth);
                var from = _cursor.AsSpan(y * cursorWidth, cursorWidth);
                for (var x = 0; x < to.Length; x++) to[x] += from[x] * weight;
            }
        }
    }

    private void BlurRows(float[] from, float[] to, int radius)
    {
        var scale = 1f / (2 * radius + 1);
        for (var y = 0; y < _height; y++)
        {
            var source = from.AsSpan(y * _width, _width);
            var result = to.AsSpan(y * _width, _width);
            float sum = 0;
            for (var x = 0; x < Math.Min(radius, source.Length); x++) sum += source[x];
            for (var x = 0; x < source.Length; x++)
            {
                if (x + radius < source.Length) sum += source[x + radius];
                result[x] = sum * scale;
                if (x >= radius) sum -= source[x - radius];
            }
        }
    }

    /// <summary>Same down the columns, but whole rows at a time, which is much kinder to the processor's cache.</summary>
    private void BlurColumns(float[] from, float[] to, int radius)
    {
        var scale = 1f / (2 * radius + 1);
        var sums = _sums.AsSpan(0, _width);
        sums.Clear();
        for (var y = 0; y < Math.Min(radius, _height); y++) Add(sums, from.AsSpan(y * _width, _width), 1);
        for (var y = 0; y < _height; y++)
        {
            if (y + radius < _height) Add(sums, from.AsSpan((y + radius) * _width, _width), 1);
            var result = to.AsSpan(y * _width, _width);
            for (var x = 0; x < result.Length; x++) result[x] = sums[x] * scale;
            if (y >= radius) Add(sums, from.AsSpan((y - radius) * _width, _width), -1);
        }

        static void Add(Span<float> sums, ReadOnlySpan<float> row, float sign)
        {
            for (var x = 0; x < row.Length; x++) sums[x] += row[x] * sign;
        }
    }

    private void Resize(int width, int height)
    {
        (_width, _height) = (width, height);
        if (_image.Length < width * height)
        {
            _image = new Vector4[width * height];
            _shadow = new float[width * height];
            _scratch = new float[width * height];
        }
        else
        {
            Array.Clear(_image, 0, width * height);
        }
        if (_sums.Length < width) _sums = new float[width];
    }

    private static Vector4 Unpack(uint bgra) => new(bgra & 0xFF, (bgra >> 8) & 0xFF, (bgra >> 16) & 0xFF, bgra >> 24);

    private static uint Pack(Vector4 colour)
    {
        var c = Vector4.Min(colour + new Vector4(0.5f), new Vector4(255));
        return (uint)c.X | (uint)c.Y << 8 | (uint)c.Z << 16 | (uint)c.W << 24;
    }
}
