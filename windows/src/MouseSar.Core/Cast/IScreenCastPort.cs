using MouseSar.Core.Protocol;

namespace MouseSar.Core.Cast;

/// <summary>A castable display and its top-left corner on the virtual desktop (pixels); its size is in <see cref="Info"/>.</summary>
public sealed record CastDisplay(DisplayInfo Info, int Left, int Top);

/// <summary>What a 投屏 shows, and its size in pixels.</summary>
public abstract record CastTarget(string Name, int Width, int Height);

/// <summary>A whole display.</summary>
public sealed record DisplayTarget(DisplayInfo Display) : CastTarget(Display.Name, Display.Width, Display.Height);

/// <summary>One window (its HWND), also while others cover it.</summary>
public sealed record WindowTarget(uint Window, string Title, int Width, int Height) : CastTarget(Title, Width, Height);

/// <summary>
/// What the 手机端 asked for: the largest picture height (0 = no limit), the bitrate (0 = adapt to the network) and the
/// frame rate.
/// </summary>
public sealed record CastSettings(int MaxHeight, int BitrateKbps, int Fps);

/// <summary>The 投屏 port: the 会话核心 routes cast requests here, and new video connections are served by it.</summary>
public interface IScreenCastPort
{
    /// <summary>The displays that can be cast right now, with where each sits on the virtual desktop.</summary>
    IReadOnlyList<CastDisplay> GetDisplays();

    /// <summary>
    /// Records that this device wants to watch <paramref name="target"/> with these settings (restarting its stream if
    /// it is already watching). Streaming starts once its video connection arrives. Must not block for long.
    /// </summary>
    void StartCast(int deviceId, CastTarget target, CastSettings settings);

    /// <summary>Stops this device's cast and closes its video connection, if any. Must not block for long.</summary>
    void StopCast(int deviceId);

    /// <summary>
    /// Whether the system cursor is in this device's picture of a display (it is unless told otherwise), also in casts it
    /// starts later. Must not block for long.
    /// </summary>
    void ShowSystemCursor(int deviceId, bool shown);

    /// <summary>
    /// Streams to a device's video connection until the cast stops or the connection drops. Blocks the calling
    /// (connection) thread.
    /// </summary>
    void ServeVideo(int deviceId, Stream stream);

    /// <summary>A cast ended because of a problem on this side: the device, and a reason for its user.</summary>
    event Action<int, string>? CastFailed;
}

/// <summary>Where 投屏 pictures come from: the displays, and casters that capture and encode one. The real one uses Windows.</summary>
public interface ICastSource
{
    IReadOnlyList<CastDisplay> GetDisplays();

    /// <summary>Prepares a caster; may throw when it cannot be done on this machine.</summary>
    ICaster Create(CastSpec spec);
}

/// <summary>What one caster has to produce.</summary>
/// <param name="Compatible">
/// Avoid everything that depends on the graphics driver (GPU conversion, hardware encoding): slower, but works everywhere.
/// </param>
public sealed record CastSpec(CastTarget Target, int Width, int Height, int Fps, int BitrateKbps, bool Compatible);

/// <summary>Captures and encodes one display or window to H.264 until disposed.</summary>
public interface ICaster : IDisposable
{
    /// <summary>How it works, for the log (e.g. the encoder and the graphics card).</summary>
    string Description { get; }

    /// <summary>SPS/PPS as the encoder reports them outside the stream (Annex B), if it does.</summary>
    byte[]? SequenceHeader { get; }

    /// <summary>Raised on a background thread when capturing or encoding fails for good. Subscribe before <see cref="Start"/>.</summary>
    event Action<Exception>? Failed;

    /// <summary>
    /// Raised on a background thread when what is captured has settled on another size than <see cref="CastSpec.Target"/>
    /// says; until it is replaced, the caster fits the new size into the old picture.
    /// </summary>
    event Action<int, int>? Resized;

    /// <summary>Begins. <paramref name="output"/> gets each access unit, whether it is a keyframe, and its time (µs), on one thread.</summary>
    /// <param name="ready">
    /// Asked before each picture: while it says no, the network or the 手机端 is behind, and the caster waits to encode the
    /// newest picture once it says yes.
    /// </param>
    void Start(Action<byte[], bool, long> output, Func<bool> ready);

    void SetBitrate(int kbps);

    /// <summary>Whether the system cursor is in the picture of a display; a window's never has it. May change at any time.</summary>
    bool SystemCursorShown { set; }

    void RequestKeyframe();
}
