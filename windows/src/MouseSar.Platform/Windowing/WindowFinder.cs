using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using static MouseSar.Platform.Windowing.WindowNative;

namespace MouseSar.Platform.Windowing;

/// <summary>Finds the windows a user would call open, and which of a program's windows and controls lies at a point.</summary>
internal static class WindowFinder
{
    /// <summary>More than anyone has open, and few enough for one protocol frame.</summary>
    private const int MostWindows = 60, LongestTitle = 120;

    private const int HtTransparent = -1;
    public const int HtClient = 1;

    private static readonly ConcurrentDictionary<string, string> ProgramNames = new();

    /// <summary>What belongs to Windows itself and looks like a window but is none.</summary>
    private static readonly HashSet<string> Shell = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow"];

    /// <summary>Those on every virtual desktop.</summary>
    public static IReadOnlyList<WindowInfo> List()
    {
        var desktops = new VirtualDesktops();
        return [.. TopLevel().Where(hwnd => IsOpenWindow(hwnd, desktops)).Take(MostWindows).Select(Describe)];
    }

    private static bool IsOpenWindow(nint hwnd, VirtualDesktops desktops)
    {
        if (!IsWindowVisible(hwnd) || Cloaked(hwnd) && !desktops.IsOnAnother(hwnd)) return false;
        var style = (long)GetWindowLongPtr(hwnd, GwlExStyle);
        if ((style & WsExToolWindow) != 0) return false;
        // What a window owns (dialogs, palettes) belongs to it, unless it asks for a taskbar button of its own.
        if (GetWindow(hwnd, GwOwner) != 0 && (style & WsExAppWindow) == 0) return false;
        return ProcessId(hwnd) != Environment.ProcessId && Title(hwnd).Length > 0 && !Shell.Contains(ClassName(hwnd));
    }

    private static WindowInfo Describe(nint hwnd)
    {
        var minimized = IsIconic(hwnd);
        var frame = Frame(hwnd);
        if (minimized)
        {
            var placement = new WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (GetWindowPlacement(hwnd, ref placement)) frame = placement.rcNormalPosition;
        }
        var title = Title(hwnd);
        if (title.Length > LongestTitle) title = title[..LongestTitle] + "…";
        return new WindowInfo((uint)hwnd, CleanText(title), ProgramName(hwnd),
            Math.Clamp(frame.Width, 0, ushort.MaxValue), Math.Clamp(frame.Height, 0, ushort.MaxValue), minimized);
    }

    /// <summary>Cutting a title may leave half of a character pair, which is no valid text.</summary>
    private static string CleanText(string text) => new([.. text.Where((c, i) =>
        char.IsHighSurrogate(c) ? i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
        : !char.IsLowSurrogate(c) || i > 0 && char.IsHighSurrogate(text[i - 1]))]);

    private static string ProgramName(nint hwnd)
    {
        var process = ProcessId(hwnd);
        if (ClassName(hwnd) == "ApplicationFrameWindow")
        {
            // Store apps live in a frame of Windows' own: the app is the one with the window inside.
            for (var child = GetWindow(hwnd, GwChild); child != 0; child = GetWindow(child, GwHwndNext))
                if (ProcessId(child) != process) { process = ProcessId(child); break; }
        }
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, process);
        if (handle == 0) return "";
        try
        {
            var path = new char[1024];
            var length = (uint)path.Length;
            return QueryFullProcessImageNameW(handle, 0, path, ref length) ? ProgramNames.GetOrAdd(new string(path, 0, (int)length), NameOf) : "";
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string NameOf(string path)
    {
        try
        {
            var name = FileVersionInfo.GetVersionInfo(path).FileDescription;
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>Menus, drop-downs and dialogs the window has open in front of it, front to back.</summary>
    public static IEnumerable<nint> InFrontOf(nint window)
    {
        var elsewhere = Cloaked(window); // on another virtual desktop, and what belongs to it with it
        var process = ProcessId(window);
        foreach (var hwnd in TopLevel())
        {
            if (hwnd == window) yield break;
            // The cheapest question first: this is asked many times a second, about every window that is open.
            if (ProcessId(hwnd) == process && IsWindowVisible(hwnd) && !IsIconic(hwnd) && (elsewhere || !Cloaked(hwnd)) && BelongsTo(hwnd, window)) yield return hwnd;
        }
    }

    /// <param name="hwnd">Another window of the same process.</param>
    private static bool BelongsTo(nint hwnd, nint window)
    {
        for (var owner = GetWindow(hwnd, GwOwner); owner != 0; owner = GetWindow(owner, GwOwner))
            if (owner == window) return true;
        // Menus and drop-downs often have no owner, but come from the same thread.
        if (ThreadId(hwnd) != ThreadId(window)) return false;
        var style = (long)GetWindowLongPtr(hwnd, GwlStyle);
        var exStyle = (long)GetWindowLongPtr(hwnd, GwlExStyle);
        return ClassName(hwnd) == "#32768"
            || (style & WsPopup) != 0 && (style & WsCaption) != WsCaption && (exStyle & (WsExToolWindow | WsExNoActivate | WsExTopmost)) != 0;
    }

    /// <summary>The top-level window that a click at this point of <paramref name="window"/> is for: itself, or a menu or dialog of its own.</summary>
    public static nint TopAt(nint window, int x, int y) => InFrontOf(window).FirstOrDefault(w => Frame(w).Contains(x, y), window);

    /// <summary>The control at a point, found by where controls are: other programs' windows in front do not matter.</summary>
    public static nint ChildAt(nint top, int x, int y)
    {
        var found = top;
        while (true)
        {
            nint next = 0;
            for (var child = GetWindow(found, GwChild); child != 0; child = GetWindow(child, GwHwndNext))
            {
                if (!IsWindowVisible(child) || !GetWindowRect(child, out var rect) || !rect.Contains(x, y)) continue;
                var style = (long)GetWindowLongPtr(child, GwlStyle);
                if ((style & WsDisabled) != 0 || ((long)GetWindowLongPtr(child, GwlExStyle) & WsExTransparent) != 0) continue;
                if ((style & 0xF) == 7 /* BS_GROUPBOX */ && ClassName(child).Contains("button", StringComparison.OrdinalIgnoreCase)) continue;
                next = child;
                break;
            }
            if (next == 0) return found;
            found = next;
        }
    }

    /// <summary>What part of the window this is (WM_NCHITTEST). A control that lets clicks through is replaced by its parent.</summary>
    public static int HitTest(ref nint hwnd, int x, int y)
    {
        while (true)
        {
            if (SendMessageTimeoutW(hwnd, 0x0084 /* WM_NCHITTEST */, 0, Point(x, y), 0x2 /* SMTO_ABORTIFHUNG */, 100, out var hit) == 0) return HtClient;
            if ((int)hit != HtTransparent) return (int)hit;
            var parent = GetAncestor(hwnd, 1 /* GA_PARENT */);
            if (parent == 0 || GetAncestor(hwnd, GaRoot) == hwnd) return HtClient;
            hwnd = parent;
        }
    }

    public static nint Point(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] path, ref uint size);
}
