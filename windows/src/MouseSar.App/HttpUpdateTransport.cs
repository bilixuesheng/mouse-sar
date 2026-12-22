using System.Diagnostics;
using MouseSar.Core.Update;

namespace MouseSar.App;

/// <summary>Real HTTP transport for the <see cref="Updater"/>.</summary>
public sealed class HttpUpdateTransport : IUpdateTransport
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MouseSar-Updater"); // GitHub's API rejects requests without one
        return http;
    }

    public async Task<TimedText> FetchTextAsync(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        var watch = Stopwatch.StartNew();
        try
        {
            var body = await Http.GetStringAsync(url, timeout.Token);
            return new TimedText(body, watch.Elapsed);
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException(e.Message, e);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{url} 超时");
        }
    }

    public async Task DownloadAsync(string url, string path, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var file = File.Create(path);
        await response.Content.CopyToAsync(file, ct);
    }
}
