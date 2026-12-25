using System.Diagnostics;
using MouseSar.Platform.Cast;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

/// <summary>
/// Whether two pictures are taken for the same exactly when they are, on the graphics card and on the processor. A machine
/// without a graphics card never casts the first way, but Windows can stand in for one here.
/// </summary>
internal static class SameProbe
{
    private const int Width = 1922, Height = 1083; // not in whole groups of the shader

    public static bool Run()
    {
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0],
            out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
        using var _ = device;
        using var __ = context;
        using (var together = device.QueryInterface<ID3D11Multithread>()) together.SetMultithreadProtected(true);
        using var comparer = PictureComparer.Create(device, context);
        if (comparer is null)
        {
            Console.WriteLine("Same pictures: this graphics device cannot tell");
            return false;
        }
        var pixels = new byte[Width * Height * 4];
        new Random(3).NextBytes(pixels);
        var (onCard, onProcessor) = (new List<string>(), new List<string>());
        using var card = Texture(device, pixels, staging: false);
        using var processor = Texture(device, pixels, staging: true);
        var clock = new Stopwatch();
        foreach (var (x, y) in new[] { (-1, 0), (0, 0), (Width / 2, Height / 2), (-1, 0), (Width - 1, 0), (0, Height - 1), (Width - 1, Height - 1), (-1, 0) })
        {
            // One pixel differs by the least there is, or none.
            var other = (byte[])pixels.Clone();
            if (x >= 0) other[(y * Width + x) * 4 + 1] ^= 1;
            using var otherOnCard = Texture(device, other, staging: false);
            using var otherOnProcessor = Texture(device, other, staging: true);
            clock.Start();
            if (comparer.Same(card, otherOnCard) != x < 0) onCard.Add($"{x},{y}");
            clock.Stop();
            if (PictureComparer.Same(context, processor, otherOnProcessor) != x < 0) onProcessor.Add($"{x},{y}");
        }
        Console.WriteLine($"Same pictures: wrong on the graphics card {(onCard.Count == 0 ? "never" : "at " + string.Join(" ", onCard))}, "
            + $"on the processor {(onProcessor.Count == 0 ? "never" : "at " + string.Join(" ", onProcessor))}; {clock.Elapsed.TotalMilliseconds / 8:0.0} ms each on Windows' stand-in for a card");
        return onCard.Count == 0 && onProcessor.Count == 0;
    }

    private static unsafe ID3D11Texture2D Texture(ID3D11Device device, byte[] pixels, bool staging)
    {
        fixed (byte* start = pixels)
        {
            return device.CreateTexture2D(new Texture2DDescription
            {
                Width = Width,
                Height = Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = staging ? ResourceUsage.Staging : ResourceUsage.Default,
                BindFlags = staging ? BindFlags.None : BindFlags.ShaderResource | BindFlags.RenderTarget,
                CPUAccessFlags = staging ? CpuAccessFlags.Read | CpuAccessFlags.Write : CpuAccessFlags.None,
            }, [new SubresourceData((nint)start, Width * 4)]);
        }
    }
}
