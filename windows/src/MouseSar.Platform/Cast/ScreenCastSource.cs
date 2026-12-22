using MouseSar.Core.Cast;

namespace MouseSar.Platform.Cast;

/// <summary>This PC's displays, captured and encoded with <see cref="ScreenCaster"/>.</summary>
public sealed class ScreenCastSource : ICastSource
{
    public IReadOnlyList<CastDisplay> GetDisplays() => [.. Displays.Enumerate().Select(m => new CastDisplay(m.Info, m.Left, m.Top))];

    public ICaster Create(CastSpec spec)
    {
        var monitor = Displays.Enumerate().FirstOrDefault(m => m.Info.Id == spec.Display.Id)
            ?? throw new InvalidOperationException("找不到这块显示器，可能已经拔掉了");
        return new ScreenCaster(monitor.Handle, spec);
    }
}
