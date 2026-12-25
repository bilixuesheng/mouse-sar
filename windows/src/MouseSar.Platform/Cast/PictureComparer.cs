using System.Runtime.InteropServices;
using System.Text;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MouseSar.Platform.Cast;

/// <summary>
/// Whether two pictures are the same, pixel by pixel. Windows hands over a new one whenever it draws the screen anew, also
/// when all that moved is a 独立光标 the picture leaves out: converting, encoding and sending that would keep the graphics
/// card, the Wi-Fi and the 手机端 busy just while the cursor should glide.
/// </summary>
internal sealed class PictureComparer : IDisposable
{
    private const string Shader = """
        Texture2D<float4> before : register(t0);
        Texture2D<float4> after : register(t1);
        RWBuffer<uint> different : register(u0);

        [numthreads(8, 8, 1)]
        void main(uint3 at : SV_DispatchThreadID)
        {
            if (any(before[at.xy] != after[at.xy])) different[0] = 1;
        }
        """;

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11Multithread _together;
    private readonly ID3D11ComputeShader _shader;
    private readonly ID3D11Buffer _answer;
    private readonly ID3D11UnorderedAccessView _answerView;
    private readonly ID3D11Buffer _readable;

    private PictureComparer(ID3D11Device device, ID3D11DeviceContext context, byte[] shader)
    {
        (_device, _context) = (device, context);
        _together = device.QueryInterface<ID3D11Multithread>();
        _shader = device.CreateComputeShader(shader);
        _answer = device.CreateBuffer(new BufferDescription(sizeof(uint), BindFlags.UnorderedAccess));
        _answerView = device.CreateUnorderedAccessView(_answer, new UnorderedAccessViewDescription(_answer, Format.R32_UInt, 0, 1));
        _readable = device.CreateBuffer(new BufferDescription(sizeof(uint), BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
    }

    /// <summary>Null where the graphics card cannot do that: then every picture counts as another one.</summary>
    public static PictureComparer? Create(ID3D11Device device, ID3D11DeviceContext context)
    {
        if (device.FeatureLevel < FeatureLevel.Level_11_0) return null;
        try { return Compile(Shader) is { } shader ? new PictureComparer(device, context, shader) : null; }
        catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or DllNotFoundException) { return null; }
    }

    /// <summary>Both must be textures of the same size and format that a shader may read.</summary>
    public unsafe bool Same(ID3D11Texture2D before, ID3D11Texture2D after)
    {
        var size = after.Description;
        using var beforeView = _device.CreateShaderResourceView(before);
        using var afterView = _device.CreateShaderResourceView(after);
        _together.Enter(); // the encoder uses the same graphics device on threads of its own
        try
        {
            _context.ClearUnorderedAccessView(_answerView, new Vortice.Mathematics.Int4(0));
            _context.CSSetShader(_shader);
            _context.CSSetShaderResources(0, [beforeView, afterView]);
            _context.CSSetUnorderedAccessView(0, _answerView);
            _context.Dispatch((size.Width + 7) / 8, (size.Height + 7) / 8, 1);
            _context.CSSetUnorderedAccessView(0, null!);
            _context.CSSetShaderResources(0, [null!, null!]);
            _context.CSSetShader(null);
            _context.CopyResource(_readable, _answer);
        }
        finally
        {
            _together.Leave();
        }
        var mapped = _context.Map(_readable, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try { return *(uint*)mapped.DataPointer == 0; }
        finally { _context.Unmap(_readable, 0); }
    }

    /// <summary>The same on the processor, for textures it may read.</summary>
    public static unsafe bool Same(ID3D11DeviceContext context, ID3D11Texture2D before, ID3D11Texture2D after)
    {
        var size = after.Description;
        var one = context.Map(before, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var other = context.Map(after, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                int top = -1, bottom = 0, left = int.MaxValue, right = 0, much = 0;
                for (var y = 0; y < size.Height; y++)
                {
                    var r = Row(one, y); var s = Row(other, y);
                    if (r.SequenceEqual(s)) continue;
                    if (top < 0) top = y;
                    bottom = y;
                    for (var x = 0; x < r.Length; x++) if (r[x] != s[x]) { left = Math.Min(left, x / 4); right = Math.Max(right, x / 4); much = Math.Max(much, Math.Abs(r[x] - s[x])); }
                }
                Console.WriteLine($"DIFF {Environment.TickCount64 % 100000} {(top < 0 ? "same" : $"{left},{top}-{right},{bottom} by {much}")}");
                return top < 0;
            }
            finally { context.Unmap(after, 0); }
        }
        finally { context.Unmap(before, 0); }

        ReadOnlySpan<byte> Row(MappedSubresource mapped, int y) => new((byte*)mapped.DataPointer + y * mapped.RowPitch, (int)size.Width * 4);
    }

    public void Dispose()
    {
        _readable.Dispose();
        _answerView.Dispose();
        _answer.Dispose();
        _shader.Dispose();
        _together.Dispose();
    }

    private static byte[]? Compile(string source)
    {
        var text = Encoding.ASCII.GetBytes(source);
        var result = D3DCompile(text, text.Length, null, 0, 0, "main", "cs_5_0", 0, 0, out var code, out var errors);
        using var problems = errors == 0 ? null : new Blob(errors);
        using var compiled = code == 0 ? null : new Blob(code);
        return result < 0 ? null : compiled?.AsBytes();
    }

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(byte[] source, nint length, [MarshalAs(UnmanagedType.LPStr)] string? name, nint defines, nint include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint effectFlags,
        out nint code, out nint errors);
}
