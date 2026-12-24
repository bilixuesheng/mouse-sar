using System.Numerics;
using System.Runtime.CompilerServices;

namespace MouseSar.Platform.Cast;

/// <summary>
/// CPU fallback for machines without a D3D11 video processor (no GPU, basic display driver, some remote sessions):
/// scales a BGRA frame into the output size, letterboxed, and converts it to NV12 (BT.709, limited range). Works on many
/// pixels at once and on one core, so that the others are left to the programs people use.
/// </summary>
internal sealed class Nv12Converter
{
    // One output row of the picture before its colours are converted, when it is not simply a source row.
    private uint[] _row = [];
    private int[] _columns = [];
    private (int Content, int Wanted, double Scale) _columnsFor;

    /// <param name="source">Top-left of the BGRA frame.</param>
    /// <param name="pitch">Bytes per source row.</param>
    /// <param name="destination">width * height * 3 / 2 bytes: the Y plane, then interleaved UV.</param>
    public unsafe void Convert(byte* source, int pitch, int contentWidth, int contentHeight, Span<byte> destination, int width, int height)
    {
        var scale = Math.Min((double)width / contentWidth, (double)height / contentHeight);
        var (w, h) = ((int)(contentWidth * scale) & ~1, (int)(contentHeight * scale) & ~1);
        var (left, top) = (((width - w) / 2) & ~1, ((height - h) / 2) & ~1);
        if (_columnsFor != (contentWidth, w, scale))
        {
            // Nearest-neighbour source column for every output column inside the picture.
            _columnsFor = (contentWidth, w, scale);
            (_columns, _row) = (new int[w], new uint[w]);
            for (var x = 0; x < w; x++) _columns[x] = Math.Min(contentWidth - 1, (int)(x / scale));
        }
        var asItIs = w == contentWidth;
        var luma = destination[..(width * height)];
        var chroma = destination.Slice(width * height, width * height / 2);
        if (h < height)
        {
            luma[..(top * width)].Fill(16);
            luma[((top + h) * width)..].Fill(16);
            chroma[..(top / 2 * width)].Fill(128);
            chroma[((top + h) / 2 * width)..].Fill(128);
        }
        for (var y = 0; y < h; y++)
        {
            var from = (uint*)(source + (nint)Math.Min(contentHeight - 1, (int)(y / scale)) * pitch);
            var pixels = asItIs ? new ReadOnlySpan<uint>(from, w) : Gather(from);
            var row = luma.Slice((top + y) * width, width);
            row[..left].Fill(16);
            row[(left + w)..].Fill(16);
            Luma(pixels, row.Slice(left, w));
            if (y % 2 != 0) continue;
            row = chroma.Slice((top + y) / 2 * width, width);
            row[..left].Fill(128);
            row[(left + w)..].Fill(128);
            Chroma(pixels, row.Slice(left, w));
        }
    }

    private unsafe ReadOnlySpan<uint> Gather(uint* from)
    {
        var (columns, row) = (_columns, _row);
        for (var x = 0; x < row.Length; x++) row[x] = from[columns[x]];
        return row;
    }

    private static void Luma(ReadOnlySpan<uint> pixels, Span<byte> to)
    {
        var x = 0;
        ref var from = ref Unsafe.AsRef(in pixels.GetPinnableReference());
        for (; x + Vector<byte>.Count <= to.Length; x += Vector<byte>.Count)
        {
            Pack(Luma(Load(ref from, x)), Luma(Load(ref from, x + Vector<uint>.Count)), Luma(Load(ref from, x + 2 * Vector<uint>.Count)),
                Luma(Load(ref from, x + 3 * Vector<uint>.Count))).CopyTo(to[x..]);
        }
        for (; x < to.Length; x++)
        {
            var (r, g, b) = ((int)(pixels[x] >> 16 & 0xFF), (int)(pixels[x] >> 8 & 0xFF), (int)(pixels[x] & 0xFF));
            to[x] = (byte)(16 + ((47 * r + 157 * g + 16 * b) >> 8));
        }
    }

    /// <summary>From the top-left pixel of each 2x2 block: U and V for two pixels, so as many bytes as there are pixels.</summary>
    private static void Chroma(ReadOnlySpan<uint> pixels, Span<byte> to)
    {
        var x = 0;
        ref var from = ref Unsafe.AsRef(in pixels.GetPinnableReference());
        for (; x + Vector<byte>.Count <= to.Length; x += Vector<byte>.Count)
        {
            Pack(Chroma(Load(ref from, x)), Chroma(Load(ref from, x + Vector<uint>.Count)), Chroma(Load(ref from, x + 2 * Vector<uint>.Count)),
                Chroma(Load(ref from, x + 3 * Vector<uint>.Count))).CopyTo(to[x..]);
        }
        for (; x < to.Length; x += 2)
        {
            var (r, g, b) = ((int)(pixels[x] >> 16 & 0xFF), (int)(pixels[x] >> 8 & 0xFF), (int)(pixels[x] & 0xFF));
            to[x] = (byte)(128 + ((-26 * r - 87 * g + 112 * b) >> 8));
            to[x + 1] = (byte)(128 + ((112 * r - 102 * g - 10 * b) >> 8));
        }
    }

    // A pixel is a 32-bit lane; its colours are worked out in 16-bit halves of that, which never overflow.

    private static Vector<uint> Luma(Vector<uint> pixels)
    {
        var blueRed = Vector.AsVectorUInt16(pixels & new Vector<uint>(0x00FF00FF)) * Vector.AsVectorUInt16(new Vector<uint>(47 << 16 | 16));
        var green = Vector.AsVectorUInt16(pixels >>> 8 & new Vector<uint>(0xFF)) * new Vector<ushort>(157);
        var both = Vector.AsVectorUInt32(blueRed);
        var sum = (both & new Vector<uint>(0xFFFF)) + (both >>> 16) + Vector.AsVectorUInt32(green);
        return (sum >>> 8) + new Vector<uint>(16);
    }

    private static Vector<uint> Chroma(Vector<uint> pixels)
    {
        // Two lanes, one pixel: the second lane takes the first one's.
        var first = Vector.AsVectorUInt64(pixels) & new Vector<ulong>(0xFFFFFF);
        var twice = Vector.AsVectorUInt32(first | first << 32);
        var blueRed = Vector.AsVectorInt16(twice & new Vector<uint>(0x00FF00FF));
        var green = Vector.AsVectorInt16(twice >>> 8 & new Vector<uint>(0xFF));
        var weighed = Vector.AsVectorInt32(blueRed * Vector.AsVectorInt16(new Vector<ulong>(Weights(112, -26, -10, 112))));
        var sum = weighed + (weighed >> 16) + Vector.AsVectorInt32(green * Vector.AsVectorInt16(new Vector<ulong>(Weights(-87, 0, -102, 0))));
        return Vector.AsVectorUInt32(((sum << 16) >> 24) + new Vector<int>(128));
    }

    private static ulong Weights(short a, short b, short c, short d) =>
        (ushort)a | (ulong)(ushort)b << 16 | (ulong)(ushort)c << 32 | (ulong)(ushort)d << 48;

    private static Vector<uint> Load(ref uint from, int at) => Unsafe.ReadUnaligned<Vector<uint>>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref from, at)));

    private static Vector<byte> Pack(Vector<uint> a, Vector<uint> b, Vector<uint> c, Vector<uint> d) =>
        Vector.Narrow(Vector.Narrow(a, b), Vector.Narrow(c, d));
}
