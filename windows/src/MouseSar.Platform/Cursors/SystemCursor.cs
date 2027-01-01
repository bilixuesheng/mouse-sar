using System.Runtime.InteropServices;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>The real system cursor: where it is, moving it (瞬移点击), and which standard shape it shows.</summary>
public static class SystemCursor
{
    internal const uint CursorShowing = 0x1;
    private const int SmXVirtualScreen = 76, SmYVirtualScreen = 77, SmCxVirtualScreen = 78, SmCyVirtualScreen = 79;

    private static readonly (int Id, CursorStyle Style)[] StandardCursors =
    [
        (32512, CursorStyle.Arrow), (32513, CursorStyle.IBeam), (32514, CursorStyle.Wait), (32515, CursorStyle.Cross),
        (32516, CursorStyle.UpArrow), (32642, CursorStyle.SizeNWSE), (32643, CursorStyle.SizeNESW), (32644, CursorStyle.SizeWE),
        (32645, CursorStyle.SizeNS), (32646, CursorStyle.SizeAll), (32648, CursorStyle.No), (32649, CursorStyle.Hand),
        (32650, CursorStyle.AppStarting), (32651, CursorStyle.Help), (32671, CursorStyle.Pin), (32672, CursorStyle.Person),
    ];

    /// <summary>The numbers Windows knows its standard cursors by.</summary>
    internal static IReadOnlyList<(int Id, CursorStyle Style)> Ids => StandardCursors;

    internal static nint Handle(CursorStyle style) => Handles.Value.First(c => c.Value == style).Key;

    /// <summary>Shared handles of the standard cursors (LoadCursor with no module returns the system's own).</summary>
    private static readonly Lazy<Dictionary<nint, CursorStyle>> Handles = new(() =>
        StandardCursors
            .Select(c => (Handle: LoadCursorW(0, c.Id), c.Style))
            .Where(c => c.Handle != 0)
            .GroupBy(c => c.Handle)
            .ToDictionary(g => g.Key, g => g.First().Style));

    /// <summary>Whether it is one of the standard cursors of Windows.</summary>
    public static bool IsStandard(nint cursor) => Handles.Value.ContainsKey(cursor);

    /// <summary>The standard cursors of Windows, as the user has set them.</summary>
    public static IReadOnlyDictionary<nint, CursorStyle> Standard => Handles.Value;

    public static (int X, int Y) Position()
    {
        GetCursorPos(out var point);
        return (point.X, point.Y);
    }

    public static void MoveTo(int x, int y) => SetCursorPos(x, y);

    public static (int Left, int Top, int Width, int Height) VirtualScreen() => (
        GetSystemMetrics(SmXVirtualScreen), GetSystemMetrics(SmYVirtualScreen),
        GetSystemMetrics(SmCxVirtualScreen), GetSystemMetrics(SmCyVirtualScreen));

    private static readonly SystemCursorVisibility Visibility = new();
    private static volatile bool _hidden;

    /// <summary>Hides the system cursor everywhere or shows it again. Windows also shows it again when this process ends.</summary>
    /// <returns>Whether Windows did it.</returns>
    public static bool Show(bool visible)
    {
        _hidden = !visible;
        return Visibility.Set(visible);
    }

    /// <summary>Why <see cref="Show"/> did not work, if it did not.</summary>
    public static string? ShowProblem => Visibility.Problem;

    /// <summary>Whether Windows reports the system cursor as showing (it may still be drawn nowhere).</summary>
    public static bool Showing()
    {
        var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        return GetCursorInfo(ref info) && (info.flags & CursorShowing) != 0;
    }

    /// <summary>The shape on screen now: a standard one, <see cref="CursorStyle.Custom"/>, or Unknown when a program hid it.</summary>
    public static CursorStyle CurrentStyle()
    {
        var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref info) || ((info.flags & CursorShowing) == 0 && !_hidden)) return CursorStyle.Unknown;
        return Handles.Value.TryGetValue(info.hCursor, out var style) ? style : CursorStyle.Custom;
    }

    /// <summary>
    /// Where the system cursor is, and which standard one; null when nobody can see it, or it is a program's own. And whether
    /// Windows put it away because a finger touches the screen: then it is back as soon as the mouse moves.
    /// </summary>
    internal static (int X, int Y, CursorStyle? Style, bool Touched) OnScreen()
    {
        var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref info)) return default;
        CursorStyle? style = info.flags == CursorShowing && !_hidden && Handles.Value.TryGetValue(info.hCursor, out var standard) ? standard : null;
        return (info.ptScreenPos.X, info.ptScreenPos.Y, style, (info.flags & 2 /* CURSOR_SUPPRESSED */) != 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CURSORINFO
    {
        public uint cbSize;
        public uint flags;
        public nint hCursor;
        public POINT ptScreenPos;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] internal static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint cursorName);
}
