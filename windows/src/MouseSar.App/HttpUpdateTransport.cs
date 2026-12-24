using MouseSar.Core.Update;

namespace MouseSar.App;

/// <summary>Real HTTP transport for the <see cref="Updater"/>.</summary>
public sealed class HttpUpdateTransport : IUpdateTransport
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10), StallTimeout = TimeSpan.FromSeconds(20);
    private const int TellEvery = 100;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MouseSar-Updater");
        return http;
    }

    public async Task<string> FetchTextAsync(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            return await Http.GetStringAsync(url, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{url} 超时");
        }
    }

    public async Task DownloadAsync(string url, string path, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(StallTimeout);
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var file = File.Create(path);
            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
            var size = response.Content.Headers.ContentLength;
            var buffer = new byte[1 << 16];
            var (done, told) = (0L, Environment.TickCount64);
            progress?.Report(new DownloadProgress(0, size));
            for (int read; (read = await body.ReadAsync(buffer, timeout.Token)) > 0;)
            {
                timeout.CancelAfter(StallTimeout);
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (Environment.TickCount64 - told < TellEvery) continue;
                told = Environment.TickCount64;
                progress?.Report(new DownloadProgress(done, size));
            }
            progress?.Report(new DownloadProgress(done, size));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("下载停住了");
        }
    }
}
