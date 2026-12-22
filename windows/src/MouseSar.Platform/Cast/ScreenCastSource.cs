using MouseSar.Core.Cast;
using MouseSar.Core.Session;

namespace MouseSar.Platform.Cast;

/// <summary>This PC's displays and windows, captured and encoded with <see cref="ScreenCaster"/>.</summary>
/// <param name="cursors">Every 独立光标 right now: those on a window that is cast alone are drawn into its picture.</param>
public sealed class ScreenCastSource(Func<IReadOnlyList<CursorVisual>> cursors) : ICastSource
{
    public IReadOnlyList<CastDisplay> GetDisplays() => [.. Displays.Enumerate().Select(m => new CastDisplay(m.Info, m.Left, m.Top))];

    public ICaster Create(CastSpec spec)
    {
        if (spec.Target is WindowTarget window) return new ScreenCaster((nint)window.Window, cursors, spec);
        var display = ((DisplayTarget)spec.Target).Display;
        var monitor = Displays.Enumerate().FirstOrDefault(m => m.Info.Id == display.Id)
            ?? throw new InvalidOperationException("找不到这块显示器，可能已经拔掉了");
        return new ScreenCaster(monitor.Handle, spec);
    }
}
