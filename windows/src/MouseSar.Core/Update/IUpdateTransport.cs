namespace MouseSar.Core.Update;

/// <summary>Network access for the <see cref="Updater"/>. The real one is HTTP; tests use a fake.</summary>
public interface IUpdateTransport
{
    /// <summary>GETs a small text resource. Throws on any failure.</summary>
    Task<string> FetchTextAsync(string url, CancellationToken ct);

    /// <summary>Downloads <paramref name="url"/> to <paramref name="path"/>, overwriting it. Throws on any failure.</summary>
    Task DownloadAsync(string url, string path, IProgress<DownloadProgress>? progress, CancellationToken ct);
}

/// <summary>How many bytes of a download are there, and of how many if that is known.</summary>
public readonly record struct DownloadProgress(long Done, long? Size);
