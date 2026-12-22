using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseSar.Core.Protocol;
using MouseSar.Core.Transfer;
using static MouseSar.Platform.Windowing.WindowNative;

namespace MouseSar.Platform.Windowing;

/// <summary>
/// Input for one window that need not be in front (ADR 0003). Ordinary programs get the window messages that real input
/// would have caused; where a program's controls do not listen to those (WPF, WinUI, store apps), UI Automation does
/// what the click means. All calls come from one thread.
/// </summary>
internal sealed class WindowInput(nint window, WindowElements elements, IClipboardPort? clipboard)
{
    private const uint WmSysCommand = 0x112, WmCommand = 0x111;
    private const uint WmMouseMove = 0x200, WmLButtonDown = 0x201, WmRButtonDown = 0x204, WmMButtonDown = 0x207, WmMouseWheel = 0x20A, WmMouseHWheel = 0x20E;
    private const uint WmKeyDown = 0x100, WmKeyUp = 0x101, WmChar = 0x102, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;
    private const uint BmClick = 0xF5, MnGetHMenu = 0x1E1, MnSelectItem = 0x1E5;
    private const int ScMinimize = 0xF020, ScMaximize = 0xF030, ScRestore = 0xF120, ScClose = 0xF060, ScKeyMenu = 0xF100;
    private const int HtCaption = 2, HtMenu = 5, HtMinButton = 8, HtMaxButton = 9, HtClose = 20;
    private const int VkTab = 9, VkReturn = 13, VkShift = 16, VkControl = 17, VkMenu = 18, VkDown = 40, VkRight = 39;
    private const int CsDblClks = 8, GclStyle = -26;
    private const int ClickSlop = 6;

    /// <summary>Programs that read the mouse and keyboard past their window: games, mostly.</summary>
    private static readonly string[] Deaf = ["UnrealWindow", "UnityWndClass", "SDL_app", "GLFW30", "Valve001", "CryENGINE", "LWJGL", "TaskManagerWindow"];

    /// <summary>Windows whose controls are drawn by a framework that does not listen to mouse messages.</summary>
    private static readonly string[] Drawn =
        ["HwndWrapper[", "Windows.UI.", "Microsoft.UI.", "WinUIDesktop", "ApplicationFrame", "XAML", "Xaml", "Shell_InputSwitch"];

    private readonly HashSet<int> _modifiers = [];
    private uint _attachedTo;
    private Pressed? _pressed;
    private (nint Control, MouseButton Button, int X, int Y, long At) _lastClick;
    private nint _typeInto;
    private nint? _focusBeforeClick;
    private ElementText? _typeIntoElement;
    private readonly HashSet<int> _keysForElement = [];
    private bool _dragging;

    /// <summary>A button that is down: where, on what, and what kind of target it is.</summary>
    private sealed record Pressed(MouseButton Button, nint Top, nint Control, int Hit, int X, int Y, bool Twice);

    /// <summary>The program had no way to take a click or a key.</summary>
    public event Action? Ignored;

    /// <summary>Whether a click, a drag and the wheel here all work with messages alone.</summary>
    public static bool TakesAllInput(nint top, int x, int y)
    {
        if (IsHungAppWindow(top) || ProcessId(top) == Environment.ProcessId || IsMenu(top)) return false;
        var name = ClassName(top);
        if (Deaf.Any(name.StartsWith) || name.StartsWith("Shell_")) return false;
        var control = WindowFinder.ChildAt(top, x, y);
        return !IsDrawn(control) && WindowFinder.HitTest(ref control, x, y) == WindowFinder.HtClient;
    }

    public void MoveTo(int x, int y)
    {
        if (_pressed is { Hit: WindowFinder.HtClient } held && !IsDrawn(held.Control))
        {
            if (!_dragging)
            {
                // Windows Forms asks Windows which button is down while the mouse moves.
                _dragging = true;
                ShareKeys(ThreadId(held.Control));
            }
            Post(held.Control, WmMouseMove, ButtonFlag(held.Button) | ModifierFlags(), At(held.Control, x, y));
            return;
        }
        if (_pressed is not null || !Find(x, y, out var top, out var control, out var hit) || hit != WindowFinder.HtClient) return;
        if (!IsMenu(top) && !IsDrawn(control)) Post(control, WmMouseMove, ModifierFlags(), At(control, x, y));
    }

    /// <param name="now">When the button went down (<see cref="Environment.TickCount64"/>): carrying out the click before may have taken long.</param>
    public void Press(MouseButton button, int x, int y, long now)
    {
        if (!Find(x, y, out var top, out var control, out var hit)) return;
        if (Deaf.Any(ClassName(window).StartsWith)) Ignored?.Invoke();
        var twice = _lastClick.Control == control && _lastClick.Button == button && now - _lastClick.At <= GetDoubleClickTime()
            && Math.Abs(_lastClick.X - x) <= ClickSlop && Math.Abs(_lastClick.Y - y) <= ClickSlop;
        // A third click in a row begins anew, as with a real mouse.
        _lastClick = twice ? default : (control, button, x, y, now);
        _pressed = new Pressed(button, top, control, hit, x, y, twice);
        if (hit != WindowFinder.HtClient || IsMenu(top)) return;
        (_typeInto, _typeIntoElement) = (control, null);
        TakeFocus(top);
        _focusBeforeClick = FocusIn(top);
        if (IsDrawn(control) || IsManagedButton(control)) return; // on release, when it is known to be a click
        var message = Down(button);
        if (twice && ((long)GetClassLongPtrW(control, GclStyle) & CsDblClks) != 0) message += 2; // WM_xBUTTONDBLCLK
        Post(control, WmMouseMove, ModifierFlags(), At(control, x, y));
        Post(control, message, ButtonFlag(button) | ModifierFlags(), At(control, x, y));
    }

    public void Release(MouseButton button, int x, int y)
    {
        if (_pressed is not { } pressed || pressed.Button != button) return;
        _pressed = null;
        var isClick = Math.Abs(pressed.X - x) <= ClickSlop && Math.Abs(pressed.Y - y) <= ClickSlop;
        if (IsMenu(pressed.Top))
        {
            if (isClick) ClickMenu(pressed.Top, x, y);
        }
        else if (pressed.Hit != WindowFinder.HtClient)
        {
            if (isClick && button == MouseButton.Left) ClickFrame(pressed);
        }
        else if (IsDrawn(pressed.Control))
        {
            if (isClick) ClickDrawn(pressed);
        }
        else if (IsManagedButton(pressed.Control) && button == MouseButton.Left)
        {
            // Windows Forms buttons look for the real mouse when a click ends, but do take this.
            if (isClick) Post(pressed.Control, BmClick, 0, 0);
        }
        else
        {
            Post(pressed.Control, Down(button) + 1, ModifierFlags(), At(pressed.Control, x, y));
        }
        if (!_dragging) return;
        Settle(pressed.Control); // as with the modifiers
        _dragging = false;
        ShareKeys(ThreadId(pressed.Control));
    }

    public void Wheel(int dx, int dy, int x, int y, bool ctrl)
    {
        if (!Find(x, y, out var top, out var control, out _)) return;
        if (IsDrawn(control) && !ctrl && WindowElements.Wheel(elements.At(top, x, y), dx, dy)) return;
        CoveredWindows.LetWheelThrough(top, x, y);
        if (ClassName(top).StartsWith("Mozilla") && !UnderRealCursor(top)) Ignored?.Invoke();
        var keys = ModifierFlags() | (ctrl ? 0x8 : 0);
        if (ctrl) SetModifiers(VkControl, down: true);
        if (dy != 0) Post(control, WmMouseWheel, (nint)(dy << 16) | keys, WindowFinder.Point(x, y));
        if (dx != 0) Post(control, WmMouseHWheel, (nint)(dx << 16) | keys, WindowFinder.Point(x, y));
        if (ctrl) SetModifiers(VkControl, down: false);
    }

    /// <summary>Firefox and Thunderbird scroll only what the real mouse points at, whatever the message says.</summary>
    private static bool UnderRealCursor(nint top) => GetCursorPos(out var at) && ProcessId(WindowFromPoint(at)) == ProcessId(top);

    public void Type(string text)
    {
        if (_typeIntoElement is not null)
        {
            WithElement(element => element.Insert(text));
            return;
        }
        var target = TypingTarget();
        foreach (var c in text.ReplaceLineEndings("\r"))
        {
            if (c != '\r')
            {
                Post(target, WmChar, c, 1);
                continue;
            }
            PostKey(target, VkReturn, down: true);
            PostKey(target, VkReturn, down: false);
        }
    }

    public void Key(int key, bool down)
    {
        if (Generic(key) is VkShift or VkControl or VkMenu)
        {
            SetModifiers(key, down);
            PostKey(TypingTarget(), key, down);
            return;
        }
        if (!down && _keysForElement.Remove(key)) return;
        if (down && _typeIntoElement is not null && !_modifiers.Contains(VkMenu) && WithElement(element => KeyFor(element, key)))
        {
            _keysForElement.Add(key);
            return;
        }
        if (key == VkTab) _typeIntoElement = null;
        PostKey(TypingTarget(), key, down);
    }

    private bool KeyFor(ElementText element, int key)
    {
        var ctrl = _modifiers.Contains(VkControl);
        if (element.Key(key, ctrl)) return true;
        if (ctrl) return false;
        var state = new byte[256];
        state[VkShift] = _modifiers.Contains(VkShift) ? (byte)0x80 : (byte)0;
        var typed = new char[8];
        var length = ToUnicode((uint)key, MapVirtualKeyW((uint)key, 0), state, typed, typed.Length, 0x4 /* leaves the dead keys alone */);
        if (length <= 0 || char.IsControl(typed[0])) return false;
        element.Insert(new string(typed, 0, length));
        return true;
    }

    /// <summary>Lets go of the program's keyboard state. Call when the control ends.</summary>
    public void LetGo()
    {
        foreach (var key in _modifiers.ToList()) SetModifiers(key, down: false);
        Detach();
    }

    private bool Find(int x, int y, out nint top, out nint control, out int hit)
    {
        (control, hit) = (0, 0);
        top = WindowFinder.TopAt(window, x, y);
        if (!IsWindow(top) || IsHungAppWindow(top)) return false;
        control = IsMenu(top) ? top : WindowFinder.ChildAt(top, x, y);
        hit = IsMenu(top) ? WindowFinder.HtClient : WindowFinder.HitTest(ref control, x, y);
        return true;
    }

    private static bool IsMenu(nint top) => ClassName(top) == "#32768";

    private static bool IsDrawn(nint control) => Drawn.Any(ClassName(control).StartsWith);

    private static bool IsManagedButton(nint control)
    {
        var name = ClassName(control);
        return name.StartsWith("WindowsForms") && name.Contains(".BUTTON.", StringComparison.OrdinalIgnoreCase);
    }

    private void ClickDrawn(Pressed click)
    {
        var path = elements.At(click.Top, click.X, click.Y);
        if (click.Button == MouseButton.Right)
        {
            if (!WindowElements.RightClick(path)) PostClick(click);
            return;
        }
        if (click.Button != MouseButton.Left) return;
        if (path.Count > 0 && WindowElements.TakesText(path[^1]))
        {
            _typeIntoElement = new ElementText(path[^1], clipboard);
            WithElement(element => element.Point(click.X, click.Y, click.Twice));
            return;
        }
        if (WindowElements.Click(path, click.Twice)) return;
        PostClick(click);
        if (path.Count <= 1) Ignored?.Invoke(); // it says nothing about what is in it
    }

    private void PostClick(Pressed click)
    {
        var at = At(click.Control, click.X, click.Y);
        Post(click.Control, WmMouseMove, 0, at);
        Post(click.Control, Down(click.Button), ButtonFlag(click.Button), at);
        Post(click.Control, Down(click.Button) + 1, 0, at);
    }

    /// <summary>The title bar's buttons and the menu bar.</summary>
    private void ClickFrame(Pressed click)
    {
        var maximized = IsZoomed(click.Top);
        switch (click.Hit)
        {
            case HtClose: Post(click.Top, WmSysCommand, ScClose, 0); break;
            case HtMinButton: Post(click.Top, WmSysCommand, ScMinimize, 0); break;
            case HtMaxButton:
            case HtCaption when click.Twice:
                Post(click.Top, WmSysCommand, maximized ? ScRestore : ScMaximize, 0);
                break;
            case HtMenu: OpenMenuBar(click); break;
        }
    }

    private void OpenMenuBar(Pressed click)
    {
        var menu = GetMenu(click.Top);
        var index = ItemAt(click.Top, menu, click.X, click.Y);
        if (index < 0) return;
        if (GetSubMenu(menu, index) == 0)
        {
            Post(click.Top, WmCommand, (nint)GetMenuItemID(menu, index), 0);
            return;
        }
        // By keyboard: Alt puts the mark on the first entry, the arrows bring it here and open it.
        TakeFocus(click.Top);
        Post(click.Top, WmSysCommand, ScKeyMenu, 0);
        Thread.Sleep(60);
        for (var i = 0; i < index; i++) PostKey(click.Top, VkRight, true);
        PostKey(click.Top, VkDown, true);
    }

    private static void ClickMenu(nint popup, int x, int y)
    {
        if (SendMessageTimeoutW(popup, MnGetHMenu, 0, 0, 2, 200, out var menu) == 0 || menu == 0) return;
        var index = ItemAt(popup, menu, x, y);
        if (index < 0) return;
        SendMessageTimeoutW(popup, MnSelectItem, index, 0, 2, 200, out _);
        PostKey(popup, GetSubMenu(menu, index) != 0 ? VkRight : VkReturn, true);
    }

    private static int ItemAt(nint hwnd, nint menu, int x, int y)
    {
        for (uint i = 0; i < GetMenuItemCount(menu); i++)
            if (GetMenuItemRect(hwnd, menu, i, out var rect) && rect.Contains(x, y)) return (int)i;
        return -1;
    }

    /// <summary>
    /// Has the program believe that it is active, without Windows agreeing: many only take a click or typing then. Within
    /// a program that is not in front, this neither raises a window nor takes the keyboard from the person at the PC.
    /// </summary>
    private void TakeFocus(nint top)
    {
        if (top == GetForegroundWindow() || FocusIn(top) != 0) return;
        var thread = ThreadId(top);
        if (_attachedTo == thread)
        {
            SetFocus(top);
            return;
        }
        if (!AttachThreadInput(GetCurrentThreadId(), thread, true)) return;
        SetFocus(top);
        AttachThreadInput(GetCurrentThreadId(), thread, false);
    }

    /// <summary>The control with the program's own keyboard focus, if that is in this window.</summary>
    private static nint FocusIn(nint top)
    {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(ThreadId(top), ref info) && info.hwndFocus != 0 && GetAncestor(info.hwndFocus, GaRoot) == top ? info.hwndFocus : 0;
    }

    private nint TypingTarget()
    {
        var top = _typeInto != 0 && IsWindow(_typeInto) ? GetAncestor(_typeInto, GaRoot) : window;
        // The program may not have come to the click before this yet, and the focus still be where it was.
        for (var tries = 0; tries < 15 && _focusBeforeClick is { } before && FocusIn(top) is var now && now == before && now != _typeInto; tries++)
            Thread.Sleep(10);
        _focusBeforeClick = null;
        // A dialog that opened since then is where one types.
        var dialog = WindowFinder.InFrontOf(window).FirstOrDefault(w => FocusIn(w) != 0);
        if (dialog != 0) top = dialog;
        TakeFocus(top);
        if (FocusIn(top) is var focus and not 0) return focus;
        return _typeInto != 0 && IsWindow(_typeInto) ? _typeInto : top;
    }

    private void WithElement(Action<ElementText> action) => WithElement(element =>
    {
        action(element);
        return true;
    });

    /// <summary>True as well when the text box would not have it.</summary>
    private bool WithElement(Func<ElementText, bool> action)
    {
        try
        {
            return action(_typeIntoElement!);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // Read-only, a password (which nobody may read), or gone.
            _typeIntoElement = null;
            Ignored?.Invoke();
            return true;
        }
    }

    private static void PostKey(nint target, int key, bool down)
    {
        var scan = MapVirtualKeyW((uint)key, 0);
        var extended = key is >= 33 and <= 40 or 45 or 46 or 91 or 92 or 93 or 163 or 165;
        var alt = AltHeld && Generic(key) != VkMenu;
        var lParam = 1u | scan << 16 | (extended ? 1u << 24 : 0) | (alt ? 1u << 29 : 0) | (down ? 0 : 3u << 30);
        var message = alt || Generic(key) == VkMenu ? down ? WmSysKeyDown : WmSysKeyUp : down ? WmKeyDown : WmKeyUp;
        Trace($"post {key:x} {(down ? "down" : "up")} to {target:x} of thread {ThreadId(target)}, page {PageKeys(target)}");
        PostMessageW(target, message, Generic(key), unchecked((nint)(int)lParam));
    }

    /// <summary>Whether Alt is among the modifiers held for a window; only one thread sends keys.</summary>
    private static bool AltHeld { get; set; }

    /// <summary>
    /// Programs ask Windows whether Ctrl is held when a key arrives. While a modifier is held, or something is dragged,
    /// the program's keyboard state is shared with this thread, which keeps the modifier or button down in it.
    /// </summary>
    private void SetModifiers(int key, bool down)
    {
        var generic = Generic(key);
        if (down) _modifiers.Add(generic);
        else
        {
            Settle(TypingTarget()); // it must have read what was posted while this was held
            _modifiers.Remove(generic);
        }
        AltHeld = _modifiers.Contains(VkMenu) && !_modifiers.Contains(VkControl);
        ShareKeys(!down && _attachedTo != 0 ? _attachedTo : ThreadId(TypingTarget()));
    }

    /// <summary>
    /// Gives the program the time to work through what was posted to it. A posted message cannot say when it has been
    /// dealt with, but a thread only goes to wait for the next one when there is none left. A browser that is drawing has
    /// many of its own in front, so that can take a while; one that never waits is given up on. It has to be found waiting
    /// a few times on end: in the middle of its work it may wait for a moment too, for its drawing or another process.
    /// </summary>
    private static void Settle(nint hwnd)
    {
        var until = Environment.TickCount64 + 600;
        var waits = 0;
        for (var i = 0; i < 5 || waits < 3 && Environment.TickCount64 < until; i++)
        {
            var clock = Stopwatch.StartNew();
            var answered = SendMessageTimeoutW(hwnd, 0 /* WM_NULL */, 0, 0, 2 /* SMTO_ABORTIFHUNG */, 200, out _);
            var took = clock.Elapsed.TotalMilliseconds;
            Thread.Sleep(10);
            waits = WaitsForMessages(hwnd) ? waits + 1 : 0;
            Trace($"settle {i}: answered={answered} in {took:0.0} ms, waits={waits}, thread {ThreadId(hwnd)}, page {PageKeys(hwnd)}");
        }
    }

    private static bool WaitsForMessages(nint hwnd)
    {
        var id = ThreadId(hwnd);
        try
        {
            using var program = Process.GetProcessById((int)ProcessId(hwnd));
            var thread = program.Threads.Cast<ProcessThread>().FirstOrDefault(t => t.Id == id);
            return thread is null || thread.ThreadState == System.Diagnostics.ThreadState.Wait && thread.WaitReason == ThreadWaitReason.UserRequest;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; } // it is gone
    }

    private void ShareKeys(uint thread)
    {
        if (_attachedTo != thread)
        {
            Detach();
            var attached = AttachThreadInput(GetCurrentThreadId(), thread, true);
            Trace($"attach to {thread}: {attached} {Marshal.GetLastPInvokeError()}");
            if (attached) _attachedTo = thread;
        }
        var state = new byte[256];
        GetKeyboardState(state);
        foreach (var modifier in new[] { VkShift, VkControl, VkMenu })
        {
            var held = _modifiers.Contains(modifier);
            state[modifier] = held ? (byte)0x80 : (byte)0;
            var (left, right) = modifier switch { VkShift => (160, 161), VkControl => (162, 163), _ => (164, 165) };
            state[left] = state[modifier];
            if (!held) state[right] = 0;
        }
        state[1] = _dragging && _pressed?.Button == MouseButton.Left ? (byte)0x80 : (byte)0;
        state[2] = _dragging && _pressed?.Button == MouseButton.Right ? (byte)0x80 : (byte)0;
        state[4] = _dragging && _pressed?.Button == MouseButton.Middle ? (byte)0x80 : (byte)0;
        var was = new byte[256];
        GetKeyboardState(was);
        var set = SetKeyboardState(state);
        Trace($"share: attached={_attachedTo} to {thread}, held={string.Join(',', _modifiers)}, set={set}, ctrl before={was[VkControl]:x}");
        if (_modifiers.Count == 0 && !_dragging) Detach();
    }

    private static string PageKeys(nint hwnd)
    {
        var text = new char[1024];
        var title = new string(text, 0, GetWindowTextW(GetAncestor(hwnd, GaRoot), text, text.Length));
        return title.IndexOf("keys=") is var at and >= 0 ? title[at..].Replace(" — Mozilla Firefox", "") : title;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, [Out] char[] text, int size);

    private static bool Traces => Environment.GetEnvironmentVariable("MOUSESAR_TRACE") is not null;

    private static void Trace(string what)
    {
        if (!Traces) return;
        var state = new byte[256];
        GetKeyboardState(state);
        Console.WriteLine($"       {Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency % 100000,6} ctrl={state[VkControl]:x} {what}");
    }

    private void Detach()
    {
        if (_attachedTo != 0) AttachThreadInput(GetCurrentThreadId(), _attachedTo, false);
        _attachedTo = 0;
    }

    private void Post(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (!PostMessageW(hwnd, message, wParam, lParam) && Marshal.GetLastPInvokeError() == 5 /* ERROR_ACCESS_DENIED */) Ignored?.Invoke();
    }

    private static nint At(nint hwnd, int x, int y)
    {
        var point = new POINT { X = x, Y = y };
        ScreenToClient(hwnd, ref point);
        return WindowFinder.Point(point.X, point.Y);
    }

    private static int Generic(int key) => key switch
    {
        160 or 161 => VkShift,
        162 or 163 => VkControl,
        164 or 165 => VkMenu,
        _ => key,
    };

    private nint ModifierFlags() => (_modifiers.Contains(VkShift) ? 0x4 : 0) | (_modifiers.Contains(VkControl) ? 0x8 : 0);

    private static uint Down(MouseButton button) => button switch
    {
        MouseButton.Left => WmLButtonDown,
        MouseButton.Right => WmRButtonDown,
        _ => WmMButtonDown,
    };

    private static nint ButtonFlag(MouseButton button) => button switch
    {
        MouseButton.Left => 0x1,
        MouseButton.Right => 0x2,
        _ => 0x10,
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicode(uint key, uint scan, byte[] state, [Out] char[] text, int size, uint flags);
    [DllImport("user32.dll")] private static extern nint GetMenu(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetSubMenu(nint menu, int index);
    [DllImport("user32.dll")] private static extern uint GetMenuItemID(nint menu, int index);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] private static extern bool GetMenuItemRect(nint hwnd, nint menu, uint item, out RECT rect);
}
