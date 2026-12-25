using System.Runtime.InteropServices;
using static MouseSar.Platform.Windowing.WindowNative;

namespace MouseSar.Platform.Windowing;

/// <summary>
/// Keeps a program that is used in the background there (ADR 0003). Some, browsers among them, bring themselves to the
/// front when clicked, and it is up to Windows to refuse:
/// <list type="bullet">
/// <item>It does while someone is at the PC, but no longer once no real mouse or key has been used for a time (200 s, if
/// nobody changed that): just how it is when only the 手机端 is used. So it is given a sign of life then: the release of
/// a key that no keyboard has and that is not down, which means nothing to the program in front.</item>
/// <item>Where that is switched off, or a program gets there anyway, what was in front is put back at once.</item>
/// </list>
/// </summary>
internal static class StaysBehind
{
    private const uint SpiGetForegroundLockTimeout = 0x2000, KeyEventUp = 0x2;
    private const byte NoSuchKey = 0xE8;

    /// <summary>How long after the input a program may still come to it.</summary>
    private static readonly TimeSpan Watched = TimeSpan.FromSeconds(1);

    private static readonly Lock Watching = new();
    private static Order? _order;

    /// <summary>How the windows were before the input, and when a real mouse or key was last used.</summary>
    private sealed record Order(nint Front, nint Window, nint Above, uint LastInput, long Since);

    /// <summary>Gives input to a window in the background.</summary>
    public static void Give(nint window, Action input)
    {
        lock (Watching)
        {
            PutBack();
            _order = null;
            var front = GetForegroundWindow();
            if (front != 0 && ProcessId(front) != ProcessId(window))
            {
                ShowLife();
                _order = new Order(front, window, Above(window), LastInput(), Environment.TickCount64);
                _ = Watch(_order);
            }
        }
        input();
    }

    /// <summary>From now on a window may be in front: it was asked for.</summary>
    public static void LetFront()
    {
        lock (Watching) _order = null;
    }

    private static async Task Watch(Order order)
    {
        while (true)
        {
            await Task.Delay(10).ConfigureAwait(false);
            lock (Watching)
            {
                if (_order != order) return;
                PutBack();
                if (Environment.TickCount64 - order.Since < Watched.TotalMilliseconds) continue;
                _order = null;
                return;
            }
        }
    }

    private static void PutBack()
    {
        if (_order is not { } order || GetForegroundWindow() is var now && (now == order.Front || ProcessId(now) != ProcessId(order.Window))) return;
        if (LastInput() != order.LastInput || !IsWindow(order.Front)) return; // someone at the PC wants it there
        WindowPort.ToFront(order.Front);
        // Not above others that it was behind, either.
        if (IsWindow(order.Above) && !IsTopmost(order.Above)) SetWindowPos(order.Window, order.Above, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpAsyncWindowPos);
    }

    /// <summary>
    /// The next window above this one, or 0. Not one of its own program: they come to the front along with it. Nor one that
    /// is always on top: put behind that, it would be so, too. The taskbar is, except behind a program that fills the screen.
    /// </summary>
    private static nint Above(nint window)
    {
        for (var above = GetWindow(window, GwHwndPrev); above != 0; above = GetWindow(above, GwHwndPrev))
        {
            if (!IsWindowVisible(above) || ProcessId(above) == ProcessId(window)) continue;
            if (ClassName(above) is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return IsTopmost(above) ? 0 : above;
        }
        return 0;
    }

    private static bool IsTopmost(nint window) => ((long)GetWindowLongPtr(window, GwlExStyle) & WsExTopmost) != 0;

    private static void ShowLife()
    {
        if (!SystemParametersInfoW(SpiGetForegroundLockTimeout, 0, out var refusesFor, 0) || refusesFor == 0) return;
        // With time to spare: a program may take a while to come to the input.
        if (unchecked((uint)Environment.TickCount - LastInput()) >= refusesFor / 2) keybd_event(NoSuchKey, 0, KeyEventUp, 0);
    }

    private static uint LastInput()
    {
        var last = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        GetLastInputInfo(ref last);
        return last.dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize, dwTime;
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint param, out uint value, uint flags);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
}
