namespace MouseSar.Platform.Cast;

/// <summary>
/// CPU fallback for machines without a D3D11 video processor (no GPU, basic display driver, some remote sessions):
/// scales a BGRA frame into the output size, letterboxed, and converts it to NV12 (BT.709, limited range).
/// </summary>
internal static class Nv12Converter
{
    /// <param name="source">Top-left of the BGRA frame.</param>
    /// <param name="pitch">Bytes per source row.</param>
    /// <param name="destination">width * height * 3 / 2 bytes: the Y plane, then interleaved UV.</param>
    public static unsafe void Convert(byte* source, int pitch, int contentWidth, int contentHeight, byte[] destination, int width, int height)
    {
        var scale = Math.Min((double)width / contentWidth, (double)height / contentHeight);
        var (w, h) = ((int)(contentWidth * scale) & ~1, (int)(contentHeight * scale) & ~1);
        var (left, top) = (((width - w) / 2) & ~1, ((height - h) / 2) & ~1);
        // Nearest-neighbour source column for every output column inside the picture.
        var columns = new int[w];
        for (var x = 0; x < w; x++) columns[x] = Math.Min(contentWidth - 1, (int)(x / scale)) * 4;

        var src = (nint)source;
        Parallel.For(0, height / 2, pair =>
        {
            var s = (byte*)src;
            for (var dy = 0; dy < 2; dy++)
            {
                var y = pair * 2 + dy;
                var yRow = y * width;
                var inside = y >= top && y < top + h;
                var srcRow = inside ? s + Math.Min(contentHeight - 1, (int)((y - top) / scale)) * pitch : null;
                for (var x = 0; x < width; x++)
                {
                    byte luma = 16;
                    if (inside && x >= left && x < left + w)
                    {
                        var p = srcRow + columns[x - left];
                        luma = (byte)(16 + ((47 * p[2] + 157 * p[1] + 16 * p[0]) >> 8));
                    }
                    destination[yRow + x] = luma;
                }
            }

            // Chroma from the top-left pixel of each 2x2 block.
            var uvRow = width * height + pair * width;
            var y0 = pair * 2;
            var insideRow = y0 >= top && y0 < top + h;
            var chromaRow = insideRow ? s + Math.Min(contentHeight - 1, (int)((y0 - top) / scale)) * pitch : null;
            for (var x = 0; x < width; x += 2)
            {
                byte u = 128, v = 128;
                if (insideRow && x >= left && x < left + w)
                {
                    var p = chromaRow + columns[x - left];
                    int r = p[2], g = p[1], b = p[0];
                    u = (byte)(128 + ((-26 * r - 87 * g + 112 * b) >> 8));
                    v = (byte)(128 + ((112 * r - 102 * g - 10 * b) >> 8));
                }
                destination[uvRow + x] = u;
                destination[uvRow + x + 1] = v;
            }
        });
    }
}
