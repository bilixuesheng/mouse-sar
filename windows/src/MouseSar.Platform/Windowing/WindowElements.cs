using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace MouseSar.Platform.Windowing;

/// <summary>
/// The controls of a program as UI Automation (the interface screen readers use) describes them. Programs whose controls
/// do not answer window messages (WPF, WinUI, store apps) can be used this way without being in front.
/// </summary>
internal sealed class WindowElements
{
    private const int BoundingRectangle = 30001, ControlType = 30003, IsOffscreen = 30022;
    private const int Invoke = 10000, Value = 10002, Scroll = 10004, ExpandCollapse = 10005, SelectionItem = 10010, Toggle = 10015, Legacy = 10018;
    private const int EditControl = 50004, DocumentControl = 50030;
    private const int DeepestLevel = 40;

    private readonly IUIAutomation _automation;
    private readonly IUIAutomationCacheRequest _rectangles;

    public WindowElements()
    {
        _automation = new CUIAutomation8();
        if (_automation is IUIAutomation2 patient)
        {
            patient.ConnectionTimeout = 1000;
            patient.TransactionTimeout = 1500;
        }
        _rectangles = _automation.CreateCacheRequest();
        _rectangles.AddProperty(BoundingRectangle);
        _rectangles.AddProperty(ControlType);
        _rectangles.AddProperty(IsOffscreen);
    }

    /// <summary>
    /// The controls at a point, from the window down to the smallest. Windows can only say what is on top there, so this
    /// goes by where the program says its controls are.
    /// </summary>
    public List<IUIAutomationElement> At(nint hwnd, int x, int y)
    {
        var path = new List<IUIAutomationElement>();
        var element = _automation.ElementFromHandle(hwnd);
        while (element is not null && path.Count < DeepestLevel)
        {
            path.Add(element);
            var children = element.FindAllBuildCache(TreeScope.TreeScope_Children, _automation.ControlViewCondition, _rectangles);
            IUIAutomationElement? next = null;
            var smallest = long.MaxValue;
            for (var i = 0; i < (children?.Length ?? 0); i++)
            {
                var child = children!.GetElement(i);
                var r = child.CachedBoundingRectangle;
                if (child.CachedIsOffscreen != 0 || x < r.left || x >= r.right || y < r.top || y >= r.bottom) continue;
                var area = (long)(r.right - r.left) * (r.bottom - r.top);
                if (area > smallest) continue; // what is smaller, or comes later, usually lies on top
                (next, smallest) = (child, area);
            }
            element = next;
        }
        return path;
    }

    public static bool TakesText(IUIAutomationElement element) => element.CurrentControlType is EditControl or DocumentControl;

    /// <summary>Does what a click on the smallest of these controls that can be clicked would do. False if none can.</summary>
    public static bool Click(List<IUIAutomationElement> path, bool twice)
    {
        // Not further out than a click would mean: the text on a button, the picture in a list entry.
        foreach (var element in Enumerable.Reverse(path).Take(4))
        {
            if (element.CurrentIsEnabled == 0) return true;
            if (twice && Pattern<IUIAutomationInvokePattern>(element, Invoke) is { } open) return Do(open.Invoke);
            if (Pattern<IUIAutomationSelectionItemPattern>(element, SelectionItem) is { } item) return Do(item.Select);
            if (Pattern<IUIAutomationTogglePattern>(element, Toggle) is { } toggle) return Do(toggle.Toggle);
            if (Pattern<IUIAutomationInvokePattern>(element, Invoke) is { } button) return Do(button.Invoke);
            if (Pattern<IUIAutomationExpandCollapsePattern>(element, ExpandCollapse) is { } list
                && list.CurrentExpandCollapseState != ExpandCollapseState.ExpandCollapseState_LeafNode)
                return Do(list.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Collapsed ? list.Expand : list.Collapse);
            if (Pattern<IUIAutomationLegacyIAccessiblePattern>(element, Legacy) is { } legacy && !string.IsNullOrEmpty(legacy.CurrentDefaultAction))
                return Do(legacy.DoDefaultAction);
        }
        return false;
    }

    public static bool RightClick(List<IUIAutomationElement> path) =>
        path.Count > 0 && path[^1] is IUIAutomationElement3 element && Do(element.ShowContextMenu);

    /// <summary>Turns the wheel over these controls. False if none of them scrolls.</summary>
    public static bool Wheel(List<IUIAutomationElement> path, int dx, int dy)
    {
        foreach (var element in Enumerable.Reverse(path))
        {
            if (Pattern<IUIAutomationScrollPattern>(element, Scroll) is not { } scroll) continue;
            var (across, down) = (dx != 0 && scroll.CurrentHorizontallyScrollable != 0, dy != 0 && scroll.CurrentVerticallyScrollable != 0);
            if (!across && !down) continue;
            // As with a real wheel: three lines a notch.
            for (var lines = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)) / 40); lines > 0; lines--)
                scroll.Scroll(across ? Step(dx > 0) : ScrollAmount.ScrollAmount_NoAmount, down ? Step(dy < 0) : ScrollAmount.ScrollAmount_NoAmount);
            return true;
        }
        return false;

        static ScrollAmount Step(bool onward) => onward ? ScrollAmount.ScrollAmount_SmallIncrement : ScrollAmount.ScrollAmount_SmallDecrement;
    }

    /// <summary>Changes the text in a text box. False if it does not let anyone.</summary>
    public static bool Edit(IUIAutomationElement element, Func<string, string> change)
    {
        if (Pattern<IUIAutomationValuePattern>(element, Value) is not { } value || value.CurrentIsReadOnly != 0) return false;
        value.SetValue(change(value.CurrentValue ?? ""));
        return true;
    }

    private static T? Pattern<T>(IUIAutomationElement element, int id) where T : class
    {
        try { return element.GetCurrentPattern(id) as T; }
        catch (COMException) { return null; }
    }

    /// <summary>Some programs only answer once the dialog that this opened is closed again: does not wait for that.</summary>
    private static bool Do(Action action)
    {
        var done = Task.Run(() =>
        {
            try { action(); return true; }
            catch (COMException) { return false; }
            catch (InvalidOperationException) { return false; }
        });
        return !done.Wait(TimeSpan.FromMilliseconds(600)) || done.Result;
    }
}
