using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using MouseSar.Core.Transfer;

namespace MouseSar.Platform.Transfer;

/// <summary>
/// The Windows clipboard. A thread of its own has an invisible window: whoever writes to the clipboard needs one, and
/// changes are announced to it.
/// </summary>
public sealed class WindowsClipboard : IClipboardPort, IDisposable
{
    private const uint CfBitmap = 2, CfUnicodeText = 13, CfHdrop = 15;
    private const uint WmClose = 0x0010, WmDestroy = 0x0002, WmClipboardUpdate = 0x031D, WmRun = 0x8000;
    private const nint MessageOnly = -3;
    private const uint Moveable = 2;

    /// <summary>A program with a large picture or a remote desktop behind its clipboard may take this long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly ConcurrentQueue<Action> _work = new();
    private readonly WndProc _proc; // kept alive: native code holds a pointer to it
    private readonly uint _png = RegisterClipboardFormatW("PNG");
    // What programs put beside a secret so that clipboard tools leave it alone (password managers do).
    private readonly uint _excluded = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint _history = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
    private readonly uint _cloud = RegisterClipboardFormatW("CanUploadToCloudClipboard");
    private nint _hwnd;

    public event Action? Changed;

    public WindowsClipboard()
    {
        _proc = OnMessage;
        using var ready = new ManualResetEventSlim();
        new Thread(() => Loop(ready)) { IsBackground = true, Name = "Clipboard" }.Start();
        ready.Wait();
    }

    public ClipboardContent Read() => Run(ReadHere, new ClipboardContent());

    public void WriteText(string text) => Run(() => WriteHere(text), false);

    public void Dispose() => PostMessageW(_hwnd, WmClose, 0, 0);

    private ClipboardContent ReadHere()
    {
        if (!Open()) return new ClipboardContent();
        try
        {
            var secret = IsClipboardFormatAvailable(_excluded) || SaysNo(_history) || SaysNo(_cloud);
            if (GetClipboardData(CfHdrop) is var drop and not 0) return new ClipboardContent(Files: Files(drop), Private: secret);
            if (Bytes(CfUnicodeText) is { } utf16)
            {
                var text = Encoding.Unicode.GetString(utf16);
                var end = text.IndexOf('\0');
                return new ClipboardContent(end < 0 ? text : text[..end], Private: secret);
            }
            return new ClipboardContent(Png: Bytes(_png) ?? BitmapAsPng(), Private: secret);
        }
        finally
        {
            CloseClipboard();
        }
    }

    private bool WriteHere(string text)
    {
        // Windows programs expect their own line ends.
        var bytes = Encoding.Unicode.GetBytes(text.ReplaceLineEndings("\r\n") + "\0");
        if (!Open()) return false;
        try
        {
            EmptyClipboard();
            var memory = GlobalAlloc(Moveable, (nuint)bytes.Length);
            if (memory == 0) return false;
            Marshal.Copy(bytes, 0, GlobalLock(memory), bytes.Length);
            GlobalUnlock(memory);
            if (SetClipboardData(CfUnicodeText, memory) != 0) return true; // the memory is the clipboard's now
            GlobalFree(memory);
            return false;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>Another program may be at the clipboard right now, for a moment.</summary>
    private bool Open()
    {
        for (var i = 0; i < 20; i++)
        {
            if (OpenClipboard(_hwnd)) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    private static List<string> Files(nint drop)
    {
        var files = new List<string>();
        var count = DragQueryFileW(drop, 0xFFFFFFFF, null, 0);
        for (uint i = 0; i < count; i++)
        {
            var path = new char[DragQueryFileW(drop, i, null, 0) + 1];
            files.Add(new string(path, 0, (int)DragQueryFileW(drop, i, path, (uint)path.Length)));
        }
        return files;
    }

    private static byte[]? Bytes(uint format)
    {
        var memory = GetClipboardData(format);
        if (memory == 0) return null;
        var from = GlobalLock(memory);
        if (from == 0) return null;
        try
        {
            var bytes = new byte[(int)GlobalSize(memory)];
            Marshal.Copy(from, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }

    private static byte[]? BitmapAsPng()
    {
        var handle = GetClipboardData(CfBitmap);
        if (handle == 0) return null;
        using var bitmap = Image.FromHbitmap(handle);
        var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    private static bool SaysNo(uint format) => IsClipboardFormatAvailable(format) && Bytes(format) is { Length: >= 4 } answer && BitConverter.ToInt32(answer) == 0;

    /// <summary>Runs <paramref name="work"/> on the window's thread; <paramref name="otherwise"/> when it takes too long or fails.</summary>
    private T Run<T>(Func<T> work, T otherwise)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Enqueue(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception e) when (e is ExternalException or ArgumentException or OutOfMemoryException) { done.SetResult(otherwise); }
        });
        PostMessageW(_hwnd, WmRun, 0, 0);
        return done.Task.Wait(Patience) ? done.Task.Result : otherwise;
    }

    private void Loop(ManualResetEventSlim ready)
    {
        var instance = GetModuleHandleW(null);
        var name = "MouseSar.Clipboard." + Guid.NewGuid().ToString("N");
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = instance,
            lpszClassName = name,
        };
        RegisterClassExW(ref wc);
        _hwnd = CreateWindowExW(0, name, "", 0, 0, 0, 0, 0, MessageOnly, 0, instance, 0);
        AddClipboardFormatListener(_hwnd);
        ready.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0) DispatchMessageW(ref msg);
    }

    private nint OnMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmRun:
                while (_work.TryDequeue(out var work)) work();
                return 0;
            case WmClipboardUpdate:
                Changed?.Invoke();
                return 0;
            case WmDestroy:
                RemoveClipboardFormatListener(hwnd);
                PostQuitMessage(0);
                return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(nint drop, uint index, [Out] char[]? name, uint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
}
