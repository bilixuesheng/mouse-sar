using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Input;

/// <summary>
/// 触屏输入 on Windows: a synthetic touch pointer device (CreateSyntheticPointerDevice, Windows 10 1809+) that up to
/// ten fingers are injected through, so Windows' own touch handling (tap, press-and-hold, panning, pinch, edge swipes,
/// the touch keyboard) applies.
/// </summary>
public sealed class TouchInjector : IDisposable
{
    private const int PointerTypeTouch = 2;
    private const int MaxContacts = 10;
    private const uint PointerFeedbackDefault = 1;
    private const uint FlagInRange = 0x2, FlagInContact = 0x4, FlagPrimary = 0x2000, FlagConfidence = 0x4000;
    private const uint FlagDown = 0x10000, FlagUpdate = 0x20000, FlagUp = 0x40000;
    private const uint TouchMaskContactArea = 0x1, TouchMaskPressure = 0x4;
    private const int ContactRadius = 4;

    private readonly Lock _lock = new();
    private nint _device;

    /// <summary>Injects one frame; see <see cref="IDesktopPort.InjectTouch"/>. Fails silently on older Windows.</summary>
    public void Inject(IReadOnlyList<TouchPoint> points)
    {
        lock (_lock)
        {
            if (_device == 0) _device = CreateSyntheticPointerDevice(PointerTypeTouch, MaxContacts, PointerFeedbackDefault);
            if (_device == 0) return;
            var primary = points.Where(p => p.Phase != TouchPhase.Up).Select(p => p.PointerId).DefaultIfEmpty(-1).Min();
            var infos = points.Take(MaxContacts).Select(p => Info(p, p.PointerId == primary)).ToArray();
            InjectSyntheticPointerInput(_device, infos, (uint)infos.Length);
        }
    }

    private static POINTER_TYPE_INFO Info(TouchPoint point, bool primary)
    {
        var flags = point.Phase switch
        {
            TouchPhase.Down => FlagDown | FlagInRange | FlagInContact,
            TouchPhase.Move => FlagUpdate | FlagInRange | FlagInContact,
            _ => FlagUp,
        } | FlagConfidence | (primary ? FlagPrimary : 0);
        return new POINTER_TYPE_INFO
        {
            type = PointerTypeTouch,
            touchInfo = new POINTER_TOUCH_INFO
            {
                pointerInfo = new POINTER_INFO
                {
                    pointerType = PointerTypeTouch,
                    pointerId = (uint)point.PointerId,
                    pointerFlags = flags,
                    ptPixelLocation = new POINT { X = point.X, Y = point.Y },
                },
                touchMask = TouchMaskContactArea | TouchMaskPressure,
                rcContact = new RECT
                {
                    Left = point.X - ContactRadius, Top = point.Y - ContactRadius,
                    Right = point.X + ContactRadius, Bottom = point.Y + ContactRadius,
                },
                pressure = point.Phase == TouchPhase.Up ? 0u : 512u,
            },
        };
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_device != 0) DestroySyntheticPointerDevice(_device);
            _device = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_INFO
    {
        public int pointerType;
        public uint pointerId;
        public uint frameId;
        public uint pointerFlags;
        public nint sourceDevice;
        public nint hwndTarget;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int inputData;
        public uint dwKeyStates;
        public ulong performanceCount;
        public int buttonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_TOUCH_INFO
    {
        public POINTER_INFO pointerInfo;
        public uint touchFlags;
        public uint touchMask;
        public RECT rcContact;
        public RECT rcContactRaw;
        public uint orientation;
        public uint pressure;
    }

    /// <summary>POINTER_TYPE_INFO with its union reduced to the touch case (the union's largest member).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_TYPE_INFO
    {
        public int type;
        public POINTER_TOUCH_INFO touchInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateSyntheticPointerDevice(int pointerType, uint maxCount, uint mode);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool InjectSyntheticPointerInput(nint device, [In] POINTER_TYPE_INFO[] pointerInfo, uint count);

    [DllImport("user32.dll")]
    private static extern void DestroySyntheticPointerDevice(nint device);
}
