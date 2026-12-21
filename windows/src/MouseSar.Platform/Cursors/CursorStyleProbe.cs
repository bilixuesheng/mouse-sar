using System.Runtime.InteropServices;
using Interop.UIAutomationClient;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cursors;

/// <summary>
/// 光标样式推断: guesses the cursor Windows would show at a point without moving the mouse. Window edges and corners
/// come from WM_NCHITTEST (resize arrows); inside a window, UI Automation tells text boxes (I-beam) and links (hand)
/// apart from the rest; a hung window shows the wait cursor. Anything else is Unknown (shown as the arrow).
/// </summary>
public sealed class CursorStyleProbe
{
    private const uint WmNcHitTest = 0x0084;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int HtClient = 1, HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13, HtTopRight = 14;
    private const int HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17, HtHelp = 21;
    private const int EditControl = 50004, HyperlinkControl = 50005, TextControl = 50020, DocumentControl = 50030;
    private const int ValuePattern = 10002;

    [ThreadStatic]
    private static IUIAutomation? _automation;

    /// <summary>Call from an MTA thread (a thread-pool thread is fine).</summary>
    public CursorStyle Infer(int x, int y)
    {
        var point = new SystemCursor.POINT { X = x, Y = y };
        var window = WindowFromPoint(point);
        if (window == 0) return CursorStyle.Unknown;
        if (IsHungAppWindow(GetAncestor(window, 2 /* GA_ROOT */))) return CursorStyle.Wait;

        var lParam = (nint)((y & 0xFFFF) << 16 | (x & 0xFFFF));
        if (SendMessageTimeoutW(window, WmNcHitTest, 0, lParam, SmtoAbortIfHung, 50, out var hit) == 0) return CursorStyle.Wait;
        switch ((int)hit)
        {
            case HtLeft or HtRight: return CursorStyle.SizeWE;
            case HtTop or HtBottom: return CursorStyle.SizeNS;
            case HtTopLeft or HtBottomRight: return CursorStyle.SizeNWSE;
            case HtTopRight or HtBottomLeft: return CursorStyle.SizeNESW;
            case HtHelp: return CursorStyle.Help;
            case HtClient: return FromAutomation(x, y);
            default: return CursorStyle.Arrow; // caption, buttons, menus, borders that do not resize
        }
    }

    private static CursorStyle FromAutomation(int x, int y)
    {
        try
        {
            _automation ??= new CUIAutomation8();
            var element = _automation.ElementFromPoint(new tagPOINT { x = x, y = y });
            if (element is null) return CursorStyle.Unknown;
            // A link's text is often a child of the hyperlink: look a few levels up.
            var walker = _automation.ControlViewWalker;
            for (var (e, depth) = (element, 0); e is not null && depth < 4; (e, depth) = (walker.GetParentElement(e), depth + 1))
            {
                if (e.CurrentControlType == HyperlinkControl) return CursorStyle.Hand;
            }
            return element.CurrentControlType switch
            {
                EditControl => CursorStyle.IBeam,
                DocumentControl => IsEditable(element) ? CursorStyle.IBeam : CursorStyle.Arrow,
                // Browsers show the I-beam over page text; desktop labels show the arrow.
                TextControl => element.CurrentFrameworkId is "Chrome" or "Gecko" ? CursorStyle.IBeam : CursorStyle.Arrow,
                _ => CursorStyle.Arrow,
            };
        }
        catch (COMException)
        {
            return CursorStyle.Unknown;
        }
    }

    private static bool IsEditable(IUIAutomationElement element) =>
        element.GetCurrentPattern(ValuePattern) is IUIAutomationValuePattern value && value.CurrentIsReadOnly == 0;

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(SystemCursor.POINT point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
}
