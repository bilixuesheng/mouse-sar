using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Transfer;
using MouseSar.Platform.Cursors;
using static MouseSar.Platform.Windowing.WindowNative;

namespace MouseSar.Platform.Windowing;

/// <summary>窗口端口 on Windows. Input is carried out in order on a thread of its own: some of it waits for the program.</summary>
public sealed class WindowPort : IWindowPort, IDisposable
{
    private const int SwShowNoActivate = 4, SwRestore = 9;
    private static readonly nint HwndBottom = 1;

    private readonly IClipboardPort? _clipboard;
    private readonly BlockingCollection<Action> _work = [];
    private readonly Dictionary<uint, WindowInput> _inputs = [];
    private readonly ConcurrentDictionary<uint, (int X, int Y)> _moves = new();
    private readonly CursorStyleProbe _styles = new();
    private WindowElements? _elements;

    /// <param name="clipboard">For Ctrl+C, X and V where the program does not take keys in the background.</param>
    public WindowPort(IClipboardPort? clipboard = null)
    {
        _clipboard = clipboard;
        var thread = new Thread(Work) { IsBackground = true, Name = "Mouse SAR window input" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private void Work()
    {
        foreach (var action in _work.GetConsumingEnumerable())
        {
            try { action(); }
            catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException or InvalidCastException)
            {
                // The window or what was in it is gone, or its program does not answer.
            }
        }
    }

    public event Action<uint>? InputIgnored;

    public IReadOnlyList<WindowInfo> GetWindows() => WindowFinder.List();

    public WindowPlace? Locate(uint window)
    {
        var hwnd = (nint)window;
        if (!IsWindow(hwnd) || !IsWindowVisible(hwnd)) return null;
        var frame = Frame(hwnd);
        return new WindowPlace(frame.Left, frame.Top, frame.Width, frame.Height, IsIconic(hwnd));
    }

    public void Restore(uint window)
    {
        var hwnd = (nint)window;
        ShowWindowAsync(hwnd, SwShowNoActivate);
        SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpAsyncWindowPos);
    }

    public void BringToFront(uint window)
    {
        StaysBehind.LetFront();
        ToFront((nint)window);
    }

    internal static void ToFront(nint hwnd)
    {
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SwRestore);
        var front = GetForegroundWindow();
        // One of its own dialogs or menus in front is as good.
        if (front == hwnd || front != 0 && GetAncestor(front, GaRootOwner) == hwnd) return;
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return;
        // Windows lets only the program in front hand that over: borrow its input state for a moment.
        var (mine, theirs) = (GetCurrentThreadId(), ThreadId(front));
        var attached = theirs != 0 && theirs != mine && !IsHungAppWindow(front) && AttachThreadInput(mine, theirs, true);
        BringWindowToTop(hwnd);
        SetForegroundWindow(hwnd);
        if (attached) AttachThreadInput(mine, theirs, false);
    }

    public bool IsInFront(uint window) => GetForegroundWindow() == (nint)window;

    public uint? TakesInputAt(int x, int y)
    {
        var top = GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), GaRoot);
        return top != 0 && WindowInput.TakesAllInput(top, x, y) ? (uint)top : null;
    }

    public void MoveTo(uint window, int x, int y)
    {
        // Only the newest place counts, however slowly the program follows.
        var waiting = false;
        _moves.AddOrUpdate(window, (x, y), (_, _) =>
        {
            waiting = true;
            return (x, y);
        });
        if (!waiting) Do(window, input => MoveNow(window, input), isMove: true);
    }

    private void MoveNow(uint window, WindowInput input)
    {
        if (_moves.TryRemove(window, out var to)) input.MoveTo(to.X, to.Y);
    }

    public void Press(uint window, MouseButton button, int x, int y)
    {
        var now = Environment.TickCount64;
        Do(window, input => input.Press(button, x, y, now));
    }

    public void Release(uint window, MouseButton button, int x, int y) => Do(window, input => input.Release(button, x, y));

    public void ScrollWheel(uint window, int dx, int dy, int x, int y) => Do(window, input => input.Wheel(dx, dy, x, y, ctrl: false));

    public void CtrlScrollWheel(uint window, int delta, int x, int y) => Do(window, input => input.Wheel(0, delta, x, y, ctrl: true));

    public void TypeText(uint window, string text) => Do(window, input => input.Type(text));

    public void PressKey(uint window, int key) => Do(window, input => input.Key(key, down: true));

    public void ReleaseKey(uint window, int key) => Do(window, input => input.Key(key, down: false));

    public CursorStyle InferCursorStyle(uint window, int x, int y)
    {
        var hwnd = (nint)window;
        var top = WindowFinder.TopAt(hwnd, x, y);
        if (IsHungAppWindow(top)) return CursorStyle.Wait;
        // Where it can be seen, all the usual means apply.
        if (GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), GaRoot) == top) return _styles.Infer(x, y);
        var control = WindowFinder.ChildAt(top, x, y);
        if (WindowFinder.HitTest(ref control, x, y) != WindowFinder.HtClient) return CursorStyle.Arrow;
        var name = ClassName(control);
        return name.Contains("EDIT", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Scintilla") ? CursorStyle.IBeam : CursorStyle.Arrow;
    }

    /// <summary>Waits until all input given so far has been carried out (for checks).</summary>
    public void Flush()
    {
        using var done = new ManualResetEventSlim();
        _work.Add(done.Set);
        done.Wait(TimeSpan.FromSeconds(20));
    }

    private void Do(uint window, Action<WindowInput> action, bool isMove = false)
    {
        if (_work.IsAddingCompleted) return;
        _work.Add(() =>
        {
            if (!_inputs.TryGetValue(window, out var input))
            {
                foreach (var closed in _inputs.Keys.Where(w => !IsWindow((nint)w)).ToList()) _inputs.Remove(closed);
                _inputs[window] = input = new WindowInput((nint)window, _elements ??= new WindowElements(), _clipboard);
                input.Ignored += () => InputIgnored?.Invoke(window);
            }
            if (isMove) action(input);
            else StaysBehind.Give((nint)window, () => action(input));
        });
    }

    public void Dispose()
    {
        if (_work.IsAddingCompleted) return;
        _work.Add(() =>
        {
            foreach (var input in _inputs.Values) input.LetGo();
        });
        _work.CompleteAdding();
    }
}
