namespace MouseSar.Core.Update;

/// <summary>Network access for the <see cref="Updater"/>. The real one is HTTP; tests use a fake.</summary>
public interface IUpdateTransport
{
    /// <summary>GETs a small text resource and says how long it took (the 测速 result). Throws on any failure: <see cref="FileNotFoundException"/> when it is not there.</summary>
    Task<TimedText> FetchTextAsync(string url, CancellationToken ct);

    /// <summary>Downloads <paramref name="url"/> to <paramref name="path"/>, overwriting it. Throws on any failure.</summary>
    Task DownloadAsync(string url, string path, CancellationToken ct);
}

public sealed record TimedText(string Body, TimeSpan Elapsed);
