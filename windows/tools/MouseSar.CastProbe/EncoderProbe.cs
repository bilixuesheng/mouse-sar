using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MouseSar.Platform.Cast;

/// <summary>EXPERIMENT: what keeps the software encoder's pictures small when the whole screen changes.</summary>
internal static class EncoderProbe
{
    private const int Width = 1024, Height = 768, Fps = 60, Kbps = 6000, Rest = 40;
    private static readonly Guid MinQp = new("0ee22c6a-a35c-4568-b5f1-9d4c2b3ab886");
    private static readonly Guid MaxQp = new("3daf6f66-a6a7-45e0-a8e5-f2743f46a3a2");
    private static readonly Guid MaxBitRate = new("9651eae4-39b9-4ebf-85ef-d7f444ec7465");

    public static void Run()
    {
        var pages = Pages();
        const uint small = Kbps * 1000 / 8 / 20;
        Try("as it is", pages, (_, _) => "");
        Try("no buffer size", pages, (codec, stage) => stage == "before" ? $"{codec.TrySet(CodecApi.BufferSize, (uint)(Kbps * 125))}" : "");
        Try("buffer after types", pages, (codec, stage) => stage == "after" ? $"{codec.TrySet(CodecApi.BufferSize, small)}" : "");
        foreach (var qp in new uint[] { 20, 24, 28 })
            Try($"min qp {qp}", pages, (codec, stage) => stage == "before" ? $"{codec.TrySet(MinQp, qp)}" : "");
        foreach (var qp in new uint[] { 24 })
            Try($"min qp {qp} after", pages, (codec, stage) => stage == "after" ? $"{codec.TrySet(MinQp, qp)}" : "");
        Try("peak constrained", pages, (codec, stage) => stage == "before"
            ? $"{codec.TrySet(CodecApi.RateControlMode, 1u)} {codec.TrySet(MaxBitRate, (uint)(Kbps * 1000))} {codec.TrySet(CodecApi.BufferSize, small)}" : "");
        Try("low delay vbr", pages, (codec, stage) => stage == "before"
            ? $"{codec.TrySet(CodecApi.RateControlMode, 4u)} {codec.TrySet(MaxBitRate, (uint)(Kbps * 1000))}" : "");
        Try("unconstrained", pages, (codec, stage) => stage == "before" ? $"{codec.TrySet(CodecApi.RateControlMode, 2u)}" : "");
        Try("not low latency", pages, (codec, stage) => stage == "before" ? $"{codec.TrySet(CodecApi.LowLatencyMode, false)}" : "");
    }

    private static void Try(string name, List<byte[]> pages, Func<ICodecAPI, string, string> change)
    {
        var said = "";
        H264Encoder.Experiment = (codec, stage) => said += " " + change(codec, stage);
        var pictures = new List<(int Bytes, bool Key, int Qp)>();
        var clock = Stopwatch.StartNew();
        try
        {
            using var encoder = new H264Encoder(null!, 0, Width, Height, Fps, Kbps, allowHardware: false);
            var n = 0;
            var total = pages.Count * Rest;
            encoder.Run(
                () => n >= total ? null : new EncoderInput(null, pages[n / Rest], n++ * 10_000_000L / Fps),
                (data, key, _) => pictures.Add((data.Length, key, H264Encoder.LastQp)),
                CancellationToken.None);
        }
        catch (Exception e) { said += $" {e.GetType().Name}: {e.Message}"; }
        Console.WriteLine($"[{name}]{said}: {pictures.Count} pictures in {clock.ElapsedMilliseconds} ms");
        for (var page = 0; page < pages.Count; page++)
            Console.WriteLine("   " + string.Join(" ", pictures.Skip(page * Rest).Take(14).Select(p => $"{p.Bytes / 1024.0:0.0}{(p.Key ? "k" : "")}/{p.Qp}")));
    }

    /// <summary>Text as in the scene probe, and a page with pictures' worth of soft shades, as NV12.</summary>
    private static List<byte[]> Pages()
    {
        var random = new Random(3);
        return Enumerable.Range(0, 5).Select(n =>
        {
            using var page = new Bitmap(Width, Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(page))
            {
                using var font = new Font("Segoe UI", 11);
                g.Clear(n % 2 == 0 ? Color.White : Color.FromArgb(30, 30, 34));
                // The third page is mostly empty, like a real one.
                for (var y = 0; y < Height; y += n == 2 ? 60 : 20)
                    g.DrawString(string.Concat(Enumerable.Range(0, n == 2 ? 90 : 260).Select(_ => (char)random.Next(33, 122))), font, n % 2 == 0 ? Brushes.Black : Brushes.Gainsboro, 0, y);
            }
            var bits = page.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var rgb = new byte[Width * Height * 4];
            Marshal.Copy(bits.Scan0, rgb, 0, rgb.Length);
            page.UnlockBits(bits);
            var nv12 = new byte[Width * Height * 3 / 2];
            Array.Fill(nv12, (byte)128, Width * Height, Width * Height / 2);
            for (var i = 0; i < Width * Height; i++) nv12[i] = (byte)(16 + (rgb[i * 4] * 25 + rgb[i * 4 + 1] * 129 + rgb[i * 4 + 2] * 66) / 256);
            return nv12;
        }).ToList();
    }
}
