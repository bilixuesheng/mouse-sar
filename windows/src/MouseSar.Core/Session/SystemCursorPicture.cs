using System.Buffers.Binary;
using System.IO.Compression;
using MouseSar.Core.Protocol;

namespace MouseSar.Core.Session;

/// <summary>What the system cursor looks like. The same one stands for the same look: compared by reference.</summary>
public sealed class SystemCursorPicture
{
    private readonly int _width, _height, _hotX, _hotY, _percent;
    private readonly byte[] _packed;

    /// <param name="argb">Its pixels, row by row from the top left, the colour not multiplied with the alpha.</param>
    /// <param name="hotX">The spot it points with.</param>
    /// <param name="percent">How big one of its pixels is on the screen, in percent of one there.</param>
    public SystemCursorPicture(uint[] argb, int width, int height, int hotX, int hotY, int percent)
    {
        while (true)
        {
            _packed = width <= SystemCursorShape.MaxSize && height <= SystemCursorShape.MaxSize ? Pack(argb.AsSpan(0, width * height)) : [];
            if (_packed.Length is > 0 and <= SystemCursorShape.MaxPacked) break;
            // Does not fit in one message (a photo for a cursor?): coarser, but as big on the screen.
            (argb, width, height) = Halve(argb, width, height);
            (hotX, hotY, percent) = (hotX / 2, hotY / 2, percent * 2);
        }
        (_width, _height, _hotX, _hotY, _percent) = (width, height, Math.Clamp(hotX, 0, width - 1), Math.Clamp(hotY, 0, height - 1), percent);
    }

    /// <summary>The message that tells a 手机端, under the number it is to know this one by.</summary>
    public SystemCursorShape As(int id) => new(id, _width, _height, _hotX, _hotY, _percent, _packed);

    private static byte[] Pack(ReadOnlySpan<uint> argb)
    {
        var bytes = new byte[argb.Length * 4];
        for (var i = 0; i < argb.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * 4), argb[i]);
        var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal)) zlib.Write(bytes);
        return packed.ToArray();
    }

    private static (uint[] Argb, int Width, int Height) Halve(uint[] argb, int width, int height)
    {
        var (w, h) = (Math.Max(1, width / 2), Math.Max(1, height / 2));
        var half = new uint[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++) half[y * w + x] = argb[Math.Min(y * 2, height - 1) * width + Math.Min(x * 2, width - 1)];
        return (half, w, h);
    }
}
