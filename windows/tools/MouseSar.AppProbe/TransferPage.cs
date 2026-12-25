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
    private const int Pieces = 24, PieceSize = 100_000, PieceMilliseconds = 300, Watched = 2400;

    /// <summary>What went wrong, if anything did.</summary>
    public static List<string> Try(nint handle, Phone phone)
    {
        var problems = new List<string>();
        SetWindowPos(handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE */);
        var window = AutomationElement.FromHandle(handle);
        var item = Find(window, AutomationElement.AutomationIdProperty, "TransferItem");
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        var arriving = Task.Run(() => phone.SendFile("大文件.bin", Pieces * PieceSize, new Slowly()));

        var at = Place(window, AutomationElement.ControlTypeProperty, ControlType.ProgressBar);
        Thread.Sleep(2 * PieceMilliseconds);
        var places = Watch(new Rectangle((int)at.X, (int)(at.Y + at.Height / 2), (int)at.Width, 1));
        var told = Watched / PieceMilliseconds;
        var jump = places.Zip(places.Skip(1), (a, b) => Math.Abs(b - a)).DefaultIfEmpty().Max();
        Console.WriteLine($"  a file arrives: {told} pieces of {at.Width / Pieces:0} px, its bar was seen in {places.Distinct().Count()} places, the largest jump {jump} px");
        if (places.Distinct().Count() < 2 * told) problems.Add("the bar of a file on its way jumps");

        var cancel = Place(window, AutomationElement.NameProperty, "取消");
        SetCursorPos((int)(cancel.X + cancel.Width / 2), (int)(cancel.Y + cancel.Height / 2));
        Thread.Sleep(100);
        mouse_event(2 /* MOUSEEVENTF_LEFTDOWN */, 0, 0, 0, 0);
        Thread.Sleep(250);
        mouse_event(4 /* MOUSEEVENTF_LEFTUP */, 0, 0, 0, 0);
        string end;
        try { end = $"{arriving.GetAwaiter().GetResult()}"; }
        catch (IOException) { end = "broken off"; } // what 取消 does
        Console.WriteLine($"  取消, held for a quarter of a second: the file was {end}");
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
        private int _left = Pieces;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_left == 0) return 0;
            if (_left-- < Pieces) Thread.Sleep(PieceMilliseconds);
            return PieceSize;
        }
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nint extra);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint parameter, nint value, uint save);
}
