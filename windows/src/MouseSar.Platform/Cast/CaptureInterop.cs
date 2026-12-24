using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace MouseSar.Platform.Cast;

/// <summary>COM interop that Windows.Graphics.Capture needs from desktop apps.</summary>
internal static class CaptureInterop
{
    private static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid CaptureFrameIid = new("FA50C623-38DA-4B32-ACF3-FA9734AD800E");
    private static readonly Guid DxgiAccessIid = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    public static GraphicsCaptureItem ItemForMonitor(nint monitor) => Item((interop, iid) => interop.CreateForMonitor(monitor, ref iid));

    public static GraphicsCaptureItem ItemForWindow(nint window) => Item((interop, iid) => interop.CreateForWindow(window, ref iid));

    private static GraphicsCaptureItem Item(Func<IGraphicsCaptureItemInterop, Guid, nint> create)
    {
        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory.ThisPtr);
        var pointer = nint.Zero;
        try
        {
            pointer = create(interop, GraphicsCaptureItemIid);
            return GraphicsCaptureItem.FromAbi(pointer);
        }
        finally
        {
            if (pointer != 0) Marshal.Release(pointer);
            Marshal.ReleaseComObject(interop);
        }
    }

    /// <summary>Wraps a D3D11 device (its IDXGIDevice) as the WinRT device the capture frame pool needs.</summary>
    public static IDirect3DDevice WinRtDevice(nint dxgiDevice)
    {
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var pointer));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
    }

    /// <summary>Windows 11 can leave out the yellow frame it draws around what is captured; Windows 10 cannot.</summary>
    public static void HideBorder(GraphicsCaptureSession session)
    {
        var unknown = Marshal.GetObjectForIUnknown(((IWinRTObject)session).NativeObject.ThisPtr);
        try
        {
            if (unknown is IGraphicsCaptureSession3 newer) newer.SetIsBorderRequired(0);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { /* then the frame stays */ }
        finally
        {
            Marshal.ReleaseComObject(unknown);
        }
    }

    /// <summary>
    /// Newer Windows 11 (24H2) gives a capture 60 pictures a second at most unless told otherwise, and picks them by the
    /// clock: from a display of any other rate they then come unevenly.
    /// </summary>
    public static void TakeEveryPicture(GraphicsCaptureSession session)
    {
        var unknown = Marshal.GetObjectForIUnknown(((IWinRTObject)session).NativeObject.ThisPtr);
        try
        {
            // 1 ms, in 100 ns: less than that counts as not set at all.
            if (unknown is IGraphicsCaptureSession5 newer) newer.SetMinUpdateInterval(10_000);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException) { /* then at most 60 */ }
        finally
        {
            Marshal.ReleaseComObject(unknown);
        }
    }

    /// <summary>
    /// The ID3D11Texture2D of a captured frame (an AddRef'd pointer). Without a .NET object for its surface: that would keep
    /// the whole picture until .NET collects it, and does not say that it is large.
    /// </summary>
    public static unsafe nint Texture(Direct3D11CaptureFrame frame)
    {
        nint captured = 0, surface = 0, access = 0, texture = 0;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((IWinRTObject)frame).NativeObject.ThisPtr, in CaptureFrameIid, out captured));
            // IDirect3D11CaptureFrame.Surface: the first after IUnknown's three and IInspectable's three.
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(void***)captured)[6])(captured, &surface));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surface, in DxgiAccessIid, out access));
            // IDirect3DDxgiInterfaceAccess.GetInterface: the first after IUnknown's three.
            fixed (Guid* iid = &Texture2DIid)
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(void***)access)[3])(access, iid, &texture));
            return texture;
        }
        finally
        {
            if (access != 0) Marshal.Release(access);
            if (surface != 0) Marshal.Release(surface);
            if (captured != 0) Marshal.Release(captured);
        }
    }

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint window, ref Guid iid);
        nint CreateForMonitor(nint monitor, ref Guid iid);
    }

    /// <summary>Windows.Graphics.Capture.IGraphicsCaptureSession3 (Windows 11), after the three methods every WinRT object has.</summary>
    [ComImport]
    [Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureSession3
    {
        void GetIids(out uint count, out nint iids);
        void GetRuntimeClassName(out nint name);
        void GetTrustLevel(out int level);
        void GetIsBorderRequired(out byte value);
        void SetIsBorderRequired(byte value);
    }

    /// <summary>Windows.Graphics.Capture.IGraphicsCaptureSession5 (Windows 11 24H2). A TimeSpan is a count of 100 ns.</summary>
    [ComImport]
    [Guid("67C0EA62-1F85-5061-925A-239BE0AC09CB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureSession5
    {
        void GetIids(out uint count, out nint iids);
        void GetRuntimeClassName(out nint name);
        void GetTrustLevel(out int level);
        void GetMinUpdateInterval(out long value);
        void SetMinUpdateInterval(long value);
    }

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);
}

/// <summary>ICodecAPI (strmif.h): runtime encoder settings such as bitrate and forced keyframes.</summary>
[ComImport]
[Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICodecAPI
{
    [PreserveSig] int IsSupported(ref Guid api);
    [PreserveSig] int IsModifiable(ref Guid api);
    [PreserveSig] int GetParameterRange(ref Guid api, nint valueMin, nint valueMax, nint steppingDelta);
    [PreserveSig] int GetParameterValues(ref Guid api, out nint values, out uint count);
    [PreserveSig] int GetDefaultValue(ref Guid api, nint value);
    [PreserveSig] int GetValue(ref Guid api, nint value);
    [PreserveSig] int SetValue(ref Guid api, [In, MarshalAs(UnmanagedType.Struct)] ref object value);
}

internal static class CodecApi
{
    public static readonly Guid LowLatencyMode = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    public static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    public static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    public static readonly Guid BufferSize = new("0db96574-b6a4-4c8b-8106-3773de0310cd");
    public static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    public static readonly Guid BPictureCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    public static readonly Guid QualityVsSpeed = new("98332df8-03cd-476b-89fa-3f9e442dec9f");
    public static readonly Guid ForceKeyFrame = new("398c1b98-8353-475a-9ef2-8f265d260345");

    public const uint RateControlCbr = 0;

    public static bool Supports(this ICodecAPI codec, Guid api) => codec.IsSupported(ref api) == 0;

    /// <summary>Sets a value; encoders that do not support it are left alone (returns false).</summary>
    public static bool TrySet(this ICodecAPI codec, Guid api, object value)
    {
        try { return codec.SetValue(ref api, ref value) >= 0; }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException) { return false; }
    }
}
