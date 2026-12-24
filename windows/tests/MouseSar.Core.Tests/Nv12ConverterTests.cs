using MouseSar.Platform.Cast;

namespace MouseSar.Core.Tests;

public class Nv12ConverterTests
{
    [Theory]
    [InlineData(1920, 1080, 0, 1920, 1080)] // as it is
    [InlineData(1366, 768, 6, 1366, 768)] // rows longer than the picture
    [InlineData(2560, 1440, 0, 1920, 1080)] // smaller
    [InlineData(901, 643, 3, 900, 642)] // odd
    [InlineData(640, 1000, 0, 1920, 1080)] // a window with bars left and right
    [InlineData(1000, 300, 0, 640, 360)] // … above and below
    [InlineData(37, 21, 1, 34, 18)] // fewer pixels than are worked on at once
    public void Converts_every_pixel_by_the_formula(int contentWidth, int contentHeight, int spare, int width, int height)
    {
        var stride = contentWidth + spare;
        var source = new uint[stride * contentHeight];
        var random = new Random(7);
        for (var i = 0; i < source.Length; i++) source[i] = (uint)random.NextInt64(1L << 32);
        // The extremes, where a sum could overflow.
        uint[] extremes = [0xFFFFFFFF, 0xFF000000, 0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0x00FFFF00, 0x00FF00FF, 0x0000FFFF];
        for (var i = 0; i < 64; i++) source[i] = extremes[i / 2 % 8];

        var result = new byte[width * height * 3 / 2];
        Array.Fill(result, (byte)77);
        var converter = new Nv12Converter();
        unsafe
        {
            fixed (uint* pixels = source)
            {
                converter.Convert((byte*)pixels, stride * 4, contentWidth, contentHeight, result, width, height);
                converter.Convert((byte*)pixels, stride * 4, contentWidth, contentHeight, result, width, height); // what it keeps does no harm
            }
        }

        Assert.Equal(ByTheFormula(source, stride, contentWidth, contentHeight, width, height), result);
    }

    /// <summary>BT.709, limited range, nearest pixel, black around it.</summary>
    private static byte[] ByTheFormula(uint[] source, int stride, int contentWidth, int contentHeight, int width, int height)
    {
        var scale = Math.Min((double)width / contentWidth, (double)height / contentHeight);
        var (w, h) = ((int)(contentWidth * scale) & ~1, (int)(contentHeight * scale) & ~1);
        var (left, top) = (((width - w) / 2) & ~1, ((height - h) / 2) & ~1);
        var result = new byte[width * height * 3 / 2];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                (int R, int G, int B)? at = null;
                if (x >= left && x < left + w && y >= top && y < top + h)
                {
                    var pixel = source[Math.Min(contentHeight - 1, (int)((y - top) / scale)) * stride + Math.Min(contentWidth - 1, (int)((x - left) / scale))];
                    at = ((int)(pixel >> 16 & 0xFF), (int)(pixel >> 8 & 0xFF), (int)(pixel & 0xFF));
                }
                result[y * width + x] = at is { } p ? (byte)(16 + ((47 * p.R + 157 * p.G + 16 * p.B) >> 8)) : (byte)16;
                if (y % 2 != 0 || x % 2 != 0) continue;
                var uv = width * height + y / 2 * width + x;
                result[uv] = at is { } u ? (byte)(128 + ((-26 * u.R - 87 * u.G + 112 * u.B) >> 8)) : (byte)128;
                result[uv + 1] = at is { } v ? (byte)(128 + ((112 * v.R - 102 * v.G - 10 * v.B) >> 8)) : (byte)128;
            }
        }
        return result;
    }
}
