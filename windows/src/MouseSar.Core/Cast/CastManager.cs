namespace MouseSar.Core.Cast;

/// <summary>
/// The real 投屏 port: remembers what each 手机端 asked to watch, and once its video connection arrives
/// (<see cref="ServeVideo"/>), streams it.
/// </summary>
public sealed class CastManager(ICastSource source) : IScreenCastPort, IDisposable
{
    /// <summary>What a 手机端 may send on its video connection, one byte each. Older ones do not send all of them.</summary>
    public const byte WantKeyframe = 1, WantCompatible = 2, PictureTaken = 3, WillReport = 4;

    private readonly Lock _lock = new();
    private readonly Dictionary<int, (CastTarget Target, CastSettings Settings)> _requests = [];
    private readonly Dictionary<int, VideoSender> _senders = [];

    /// <summary>The devices whose picture has no system cursor.</summary>
    private readonly HashSet<int> _withoutCursor = [];

    /// <summary>Once a graphics driver let a cast down here, later casts do not try it again (until the app restarts).</summary>
    private volatile bool _compatible;

    /// <summary>What happens to casts, for the log: a short text and, for problems, the exception.</summary>
    public event Action<string, Exception?>? Report;

    public event Action<int, string>? CastFailed;

    /// <summary>The last cast is over, and all that it used is taken down. Raised on its thread.</summary>
    public event Action? AllEnded;

    public IReadOnlyList<CastDisplay> GetDisplays() => source.GetDisplays();

    public void StartCast(int deviceId, CastTarget target, CastSettings settings)
    {
        VideoSender? sender;
        lock (_lock)
        {
            _requests[deviceId] = (target, settings);
            _senders.TryGetValue(deviceId, out sender);
        }
        // Restarting waits for the old caster to finish: not on the caller's thread, which holds the 会话核心's lock.
        if (sender is not null) ThreadPool.QueueUserWorkItem(_ => sender.Retarget(target, settings));
    }

    public void StopCast(int deviceId)
    {
        VideoSender? sender;
        lock (_lock)
        {
            _requests.Remove(deviceId);
            _senders.Remove(deviceId, out sender);
        }
        if (sender is not null) ThreadPool.QueueUserWorkItem(_ => sender.Dispose());
    }

    public void ShowSystemCursor(int deviceId, bool shown)
    {
        lock (_lock)
        {
            if (shown) _withoutCursor.Remove(deviceId);
            else _withoutCursor.Add(deviceId);
            if (_senders.TryGetValue(deviceId, out var sender)) sender.ShowSystemCursor(shown);
        }
    }

    public void ServeVideo(int deviceId, Stream stream)
    {
        VideoSender sender;
        VideoSender? old;
        lock (_lock)
        {
            if (!_requests.TryGetValue(deviceId, out var request)) return;
            _senders.Remove(deviceId, out old);
            sender = new VideoSender(stream, source, request.Target, request.Settings, _compatible);
            sender.ShowSystemCursor(!_withoutCursor.Contains(deviceId));
            _senders[deviceId] = sender;
        }
        old?.Dispose();
        sender.Report += (message, e) => Report?.Invoke(message, e);
        sender.FellBack += () => _compatible = true;
        // On another thread: whoever listens takes the 会话核心's lock, which must never wait for this sender's.
        sender.Failed += reason => ThreadPool.QueueUserWorkItem(_ => CastFailed?.Invoke(deviceId, reason));
        sender.Start();

        var buffer = new byte[64];
        try
        {
            while (!sender.Ended && stream.Read(buffer) is > 0 and var read)
            {
                foreach (var wish in buffer.AsSpan(0, read))
                {
                    if (wish == PictureTaken) sender.PictureTaken();
                    else if (wish == WillReport) sender.WillReport();
                    else if (wish == WantKeyframe) sender.RequestKeyframe();
                    else if (wish == WantCompatible) sender.UseCompatible("手机端显示不出画面", null);
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        lock (_lock)
        {
            if (_senders.TryGetValue(deviceId, out var current) && current == sender) _senders.Remove(deviceId);
        }
        sender.Dispose();
        bool last;
        lock (_lock) last = _senders.Count == 0;
        if (last) AllEnded?.Invoke();
    }

    public void Dispose()
    {
        List<VideoSender> senders;
        lock (_lock)
        {
            senders = [.. _senders.Values];
            _senders.Clear();
            _requests.Clear();
        }
        foreach (var sender in senders) sender.Dispose();
    }
}
