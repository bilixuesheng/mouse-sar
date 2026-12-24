namespace MouseSar.Core.Update;

/// <summary>Network access for the <see cref="Updater"/>. The real one is HTTP; tests use a fake.</summary>
public interface IUpdateTransport
{
    /// <summary>GETs a small text resource. Throws on any failure.</summary>
    Task<string> FetchTextAsync(string url, CancellationToken ct);

    /// <summary>Downloads <paramref name="url"/> to <paramref name="path"/>, overwriting it. Throws on any failure.</summary>
    /// <param name="progress">Told how much of it is there, from 0 to 1, when that is known.</param>
    Task DownloadAsync(string url, string path, IProgress<double>? progress, CancellationToken ct);
}
