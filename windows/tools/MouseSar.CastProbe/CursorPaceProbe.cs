using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Cast;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Platform.Cursors;

/// <summary>
/// How evenly a 独立光标 moves on this PC's own screen, without a cast and with one, and what that costs Windows' compositor
/// (dwm.exe; on a machine without a graphics card its processor time is all the drawing it does).
/// </summary>
internal static class CursorPaceProbe
{
    public static bool Run(ICastSource source, DisplayInfo display)
    {
        foreach (var round in new[] { 1, 2 })
        {
            Measure($"{round} no cast", source, display, cast: false, leftOut: false);
            Measure($"{round} no cast, left out", source, display, cast: false, leftOut: true);
            Measure($"{round} cast", source, display, cast: true, leftOut: false);
            Measure($"{round} cast, left out", source, display, cast: true, leftOut: true);
        }
        return true;
    }

    public static int Resize(int width, int height)
    {
        var mode = new byte[220]; // DEVMODEW
        BitConverter.TryWriteBytes(mode.AsSpan(68), (short)mode.Length);
        BitConverter.TryWriteBytes(mode.AsSpan(72), 0x80000 | 0x100000);
        BitConverter.TryWriteBytes(mode.AsSpan(172), width);
        BitConverter.TryWriteBytes(mode.AsSpan(176), height);
        return ChangeDisplaySettingsW(mode, 0);
    }

    [DllImport("user32.dll")] private static extern int ChangeDisplaySettingsW(byte[] mode, uint flags);

    private static void Measure(string name, ICastSource source, DisplayInfo display, bool cast, bool leftOut)
    {
        var clock = Stopwatch.StartNew();
        var frames = new List<double>();
        using var overlay = new CursorOverlay(() =>
        {
            var at = clock.Elapsed;
            lock (frames) frames.Add(at.TotalMilliseconds);
            var angle = at.TotalSeconds * 3;
            return [new CursorVisual(1, display.Width / 2 + 250 * Math.Cos(angle), display.Height / 2 + 250 * Math.Sin(angle),
                CursorStyle.Arrow, 1, -10 * Math.Sin(angle), 10 * Math.Cos(angle), 0xFFFFFF, 0x1C94FF, 70, "手机", Angle: 15 * Math.Sin(angle), LeftOut: leftOut)];
        });
        using var sender = cast ? new VideoSender(new PaceProbe.Network(clock), source, new DisplayTarget(display), new CastSettings(0, 6000, 60)) : null;
        sender?.Start();
        Thread.Sleep(1500);
        lock (frames) frames.Clear();
        var cost = new Cost();
        var (dwm, composed) = (DwmTime(), Composed());
        Thread.Sleep(5000);
        var (after, composedAfter) = (DwmTime(), Composed());
        var used = cost.SoFar();
        List<double> gaps;
        lock (frames) gaps = [.. frames.Zip(frames.Skip(1), (a, b) => b - a).Order()];
        var typical = gaps[gaps.Count / 2];
        Console.WriteLine($"Cursor {name}: {gaps.Count / 5.0:0.0} frames/s, {PaceProbe.Spread(gaps)} ms, {gaps.Count(g => g > 1.5 * typical)} late; "
            + $"Windows composed {(composedAfter.Frames - composed.Frames) / 5.0:0.0}/s of {(composedAfter.Refreshes - composed.Refreshes) / 5.0:0.0} refreshes, "
            + $"dwm {(after - dwm) / 50:0.0}% of a processor; {used}");
    }

    private static double DwmTime() => Process.GetProcessesByName("dwm").Sum(p =>
    {
        try { return p.TotalProcessorTime.TotalMilliseconds; }
        catch (System.ComponentModel.Win32Exception) { return 0; }
    });

    /// <summary>How many times the screen was refreshed so far, and how many pictures Windows composed for it.</summary>
    private static (long Refreshes, long Frames) Composed()
    {
        var info = new byte[292]; // DWM_TIMING_INFO, which has no gaps between its fields
        BitConverter.TryWriteBytes(info, info.Length);
        return DwmGetCompositionTimingInfo(0, info) == 0 ? (BitConverter.ToInt64(info, 36), BitConverter.ToInt64(info, 56)) : (0, 0);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(nint window, byte[] info);
}
