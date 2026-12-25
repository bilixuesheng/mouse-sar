using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using MouseSar.Core.Protocol;

/// <summary>
/// 互传 in the window while a slow file arrives, looked at and pressed like a user does: its bar has to glide from one
/// place to the next, and 取消 has to work for a finger that takes its time.
/// </summary>
internal static class TransferPage
{
    /// <summary>First large pieces, to see the bar go from one to the next; then small ones as fast as a real file reports, for 取消.</summary>
    private const int Large = 12, LargeSize = 100_000, LargeMilliseconds = 300, Small = 250, SmallSize = 5_000, SmallMilliseconds = 30;
    private const int Whole = Large * LargeSize + Small * SmallSize, Watched = 2400, Held = 500;

    /// <summary>What went wrong, if anything did.</summary>
    public static List<string> Try(nint handle, Phone phone)
    {
        var problems = new List<string>();
        SetWindowPos(handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE */);
        var window = AutomationElement.FromHandle(handle);
        var item = Find(window, AutomationElement.AutomationIdProperty, "TransferItem");
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        var since = Stopwatch.StartNew();
        var arriving = Task.Run(() => phone.SendFile("大文件.bin", Whole, new Slowly()));

        var at = Place(window, AutomationElement.ControlTypeProperty, ControlType.ProgressBar);
        Thread.Sleep(2 * LargeMilliseconds);
        var places = Watch(new Rectangle((int)at.X, (int)(at.Y + at.Height / 2), (int)at.Width, 1));
        var (piece, moves) = (at.Width * LargeSize / Whole, places.Zip(places.Skip(1), (a, b) => b - a).DefaultIfEmpty().ToList());
        Console.WriteLine($"  a file arrives: {Watched / LargeMilliseconds} pieces of {piece:0} px; its bar was seen in {places.Distinct().Count()} places,"
            + $" went forward {moves.Max()} px at once at most and back {-moves.Min()} px");
        // One that jumps has a single place for each piece; one that is built anew starts over from the left.
        if (places.Distinct().Count() < 2 * Watched / LargeMilliseconds || moves.Min() < -1) problems.Add("the bar of a file on its way does not glide");

        Thread.Sleep(Math.Max(0, Large * LargeMilliseconds - (int)since.ElapsedMilliseconds) + 200);
        var cancel = Place(window, AutomationElement.NameProperty, "取消");
        SetCursorPos((int)(cancel.X + cancel.Width / 2), (int)(cancel.Y + cancel.Height / 2));
        Thread.Sleep(100);
        mouse_event(2 /* MOUSEEVENTF_LEFTDOWN */, 0, 0, 0, 0);
        Thread.Sleep(Held);
        mouse_event(4 /* MOUSEEVENTF_LEFTUP */, 0, 0, 0, 0);
        string end;
        try { end = $"{arriving.GetAwaiter().GetResult()}"; }
        catch (IOException) { end = "broken off"; } // what 取消 does
        Console.WriteLine($"  取消, held for {Held} ms while the file goes on: the file was {end}");
        if (end != "broken off") problems.Add("取消 did nothing while a file arrived");
        return problems;

        // How far the bar goes, in pixels, as often as the screen can be read. Its far end is still empty.
        List<int> Watch(Rectangle line)
        {
            using var picture = new Bitmap(line.Width, line.Height);
            using var graphics = Graphics.FromImage(picture);
            var seen = new List<int>();
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < Watched; Thread.Sleep(5))
            {
                graphics.CopyFromScreen(line.Location, Point.Empty, line.Size);
                var (empty, end) = (picture.GetPixel(line.Width - 5, 0), line.Width - 5);
                while (end > 0 && picture.GetPixel(end - 1, 0) == empty) end--;
                seen.Add(end);
            }
            return seen;
        }
    }

    public static void AnimationsOn() => SystemParametersInfoW(0x1043 /* SPI_SETCLIENTAREAANIMATION */, 0, 1, 0);

    private static AutomationElement Find(AutomationElement window, AutomationProperty property, object value)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10); Thread.Sleep(50))
            if (window.FindFirst(TreeScope.Descendants, new PropertyCondition(property, value)) is { } found) return found;
        throw new TimeoutException($"{value} is not in the window.");
    }

    /// <summary>Where it is on the screen, once it is there: what has just come into the window has no place yet, and may be gone again.</summary>
    private static System.Windows.Rect Place(AutomationElement window, AutomationProperty property, object value)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10); Thread.Sleep(50))
        {
            try
            {
                if (Find(window, property, value).Current.BoundingRectangle is { IsEmpty: false, Width: > 0, Height: > 0 } at) return at;
            }
            catch (ElementNotAvailableException) { }
        }
        throw new TimeoutException($"{value} never got a place in the window.");
    }

    /// <summary>A file that takes its time.</summary>
    private sealed class Slowly : MemoryStream
    {
        private int _read;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_read == Large + Small) return 0;
            var large = _read++ < Large;
            Thread.Sleep(large ? LargeMilliseconds : SmallMilliseconds);
            return large ? LargeSize : SmallSize;
        }
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nint extra);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint parameter, nint value, uint save);
}
