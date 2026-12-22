using System.Runtime.InteropServices;
using Interop.UIAutomationClient;
using MouseSar.Core.Transfer;

namespace MouseSar.Platform.Windowing;

/// <summary>
/// Typing into a text box that does not listen to window messages (WPF, WinUI, store apps), through UI Automation alone:
/// it can say and set what its text is, where the cursor stands and what is selected.
/// </summary>
internal sealed class ElementText(IUIAutomationElement element, IClipboardPort? clipboard)
{
    private const int ValuePattern = 10002, TextPattern = 10014, DocumentControl = 50030;
    private const int VkBack = 8, VkReturn = 13, VkEnd = 35, VkHome = 36, VkLeft = 37, VkRight = 39, VkDelete = 46;

    private readonly IUIAutomationTextPattern? _text = element.GetCurrentPattern(TextPattern) as IUIAutomationTextPattern;
    private readonly IUIAutomationValuePattern? _value = element.GetCurrentPattern(ValuePattern) as IUIAutomationValuePattern;

    /// <summary>A click: the cursor goes there, or with <paramref name="twice"/> the word there is selected.</summary>
    public void Point(int x, int y, bool twice)
    {
        if (_text?.RangeFromPoint(new tagPOINT { x = x, y = y }) is not { } range) return;
        if (twice) range.ExpandToEnclosingUnit(TextUnit.TextUnit_Word);
        range.Select();
    }

    public void Insert(string text) => Edit((before, _, after) => (before + text, after));

    /// <summary>What this key does in a text box. False when it is for the window instead.</summary>
    public bool Key(int key, bool ctrl)
    {
        switch (key)
        {
            case 'A' when ctrl: _text?.DocumentRange.Select(); return true;
            case 'C' when ctrl: Copy(); return true;
            case 'X' when ctrl && Copy(): Insert(""); return true;
            case 'V' when ctrl:
                if (clipboard?.Read().Text is { } pasted) Insert(pasted);
                return true;
            case VkBack: Edit((before, selected, after) => (selected.Length > 0 ? before : before[..^LastLength(before)], after)); return true;
            case VkDelete: Edit((before, selected, after) => (before, selected.Length > 0 ? after : after[FirstLength(after)..])); return true;
            case VkReturn when !ctrl && ManyLines: Insert("\r\n"); return true;
            case VkLeft: Move((before, selected) => selected.Length > 0 ? before.Length : before.Length - LastLength(before)); return true;
            case VkRight: Move((before, selected) => before.Length + (selected.Length > 0 ? selected.Length : FirstLength(Whole[before.Length..]))); return true;
            case VkHome: Move((before, _) => before.LastIndexOfAny(['\r', '\n']) + 1); return true;
            case VkEnd:
                Move((before, _) => Whole.IndexOfAny(['\r', '\n'], before.Length) is var end and >= 0 ? end : Whole.Length);
                return true;
            default: return false;
        }
    }

    private string Whole => _value?.CurrentValue ?? "";

    /// <summary>Nothing says it outright: by its kind, its text, and whether three lines fit in.</summary>
    private bool ManyLines
    {
        get
        {
            if (element.CurrentControlType == DocumentControl || Whole.AsSpan().IndexOfAny('\r', '\n') >= 0) return true;
            var box = element.CurrentBoundingRectangle;
            return box.bottom - box.top > 60;
        }
    }

    private bool Copy()
    {
        var (_, selected, _) = Parts();
        if (selected.Length == 0 || clipboard is null) return false;
        clipboard.WriteText(selected);
        return true;
    }

    private void Edit(Func<string, string, string, (string Before, string After)> change)
    {
        if (_value is null || _value.CurrentIsReadOnly != 0) throw new InvalidOperationException("Nobody may change this text");
        var (before, selected, after) = Parts();
        (before, after) = change(before, selected, after);
        _value.SetValue(before + after);
        PutCursor(before);
    }

    private void Move(Func<string, string, int> to)
    {
        var (before, selected, _) = Parts();
        PutCursor(Whole[..Math.Clamp(to(before, selected), 0, Whole.Length)]);
    }

    /// <summary>The text before, in and after the selection. Where the program does not tell, the cursor is at the end.</summary>
    private (string Before, string Selected, string After) Parts()
    {
        var whole = Whole;
        try
        {
            if (_text?.GetSelection() is { Length: > 0 } ranges)
            {
                var selection = ranges.GetElement(0);
                var start = _text.DocumentRange.Clone();
                start.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, selection, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
                var (before, selected) = (start.GetText(-1), selection.GetText(-1));
                if (whole.StartsWith(before + selected, StringComparison.Ordinal)) return (before, selected, whole[(before.Length + selected.Length)..]);
            }
        }
        catch (COMException) { /* does not tell */ }
        return (whole, "", "");
    }

    private void PutCursor(string before)
    {
        if (_text?.DocumentRange.Clone() is not { } range) return;
        range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, range, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
        // What one steps over with an arrow key counts as one: a line break, an emoji.
        var steps = new System.Globalization.StringInfo(before).LengthInTextElements;
        if (steps > 0) range.Move(TextUnit.TextUnit_Character, steps);
        range.Select();
    }

    private static int LastLength(string text) =>
        text.Length == 0 ? 0 : text.Length - System.Globalization.StringInfo.ParseCombiningCharacters(text)[^1];

    private static int FirstLength(string text) => System.Globalization.StringInfo.GetNextTextElementLength(text);
}
