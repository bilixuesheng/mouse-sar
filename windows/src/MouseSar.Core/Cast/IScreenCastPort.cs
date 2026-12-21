using MouseSar.Core.Protocol;

namespace MouseSar.Core.Cast;

/// <summary>A castable display and its top-left corner on the virtual desktop (pixels); its size is in <see cref="Info"/>.</summary>
public sealed record CastDisplay(DisplayInfo Info, int Left, int Top);

/// <summary>The 投屏 port: the 会话核心 routes cast requests here; the real adapter captures, encodes and streams.</summary>
public interface IScreenCastPort
{
    /// <summary>The displays that can be cast right now, with where each sits on the virtual desktop.</summary>
    IReadOnlyList<CastDisplay> GetDisplays();

    /// <summary>
    /// Records that this device wants to watch <paramref name="display"/> with these settings (restarting its stream if
    /// it is already watching). Streaming starts once its video connection arrives. Must not block for long.
    /// </summary>
    void StartCast(int deviceId, DisplayInfo display, StartCast request);

    /// <summary>Stops this device's cast and closes its video connection, if any.</summary>
    void StopCast(int deviceId);
}
