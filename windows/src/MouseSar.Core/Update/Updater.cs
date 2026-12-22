using System.Security.Cryptography;
using System.Text.Json;

namespace MouseSar.Core.Update;

/// <summary>
/// 更新器: checks GitHub Releases for a newer version and downloads a release asset from the fastest
/// of GitHub 直连 and the mirrors, verified against the release's SHA256SUMS.txt; a source whose file
/// fails verification is dropped for the next fastest.
/// </summary>
/// <param name="mirrors">Mirror URL prefixes (the GitHub URL is appended); null = <see cref="BuiltInMirrors"/>.</param>
public sealed class Updater(IUpdateTransport transport, IEnumerable<string>? mirrors = null)
{
    public const string Repo = "bilixuesheng/mouse-sar";
    public const string LatestReleaseApi = $"https://api.github.com/repos/{Repo}/releases/latest";
    public const string ChecksumsAsset = "SHA256SUMS.txt";

    /// <summary>Public GitHub download accelerators, used unless the user sets their own list.</summary>
    public static readonly IReadOnlyList<string> BuiltInMirrors =
        ["https://ghfast.top/", "https://gh-proxy.com/", "https://ghproxy.net/"];

    private const string Direct = "";

    private readonly IReadOnlyList<string> _sources =
        new[] { Direct }.Concat((mirrors ?? BuiltInMirrors).Select(NormalizeMirror).Where(m => m != Direct))
            .Distinct().ToList();

    /// <summary>The latest release version if it is newer than <paramref name="current"/>, else null.</summary>
    public async Task<AppVersion?> CheckForUpdateAsync(AppVersion current, CancellationToken ct = default)
    {
        string body;
        try { body = (await transport.FetchTextAsync(LatestReleaseApi, ct)).Body; }
        catch (FileNotFoundException) { throw new UpdateFailedException("Mouse SAR 还没有发布过正式版本，暂时没有可更新的。"); }
        using var json = JsonDocument.Parse(body);
        var latest = AppVersion.Parse(json.RootElement.GetProperty("tag_name").GetString()!);
        return latest.CompareTo(current) > 0 ? latest : null;
    }

    /// <summary>
    /// Downloads <paramref name="assetName"/> of release <paramref name="version"/> to <paramref name="destPath"/>.
    /// Returns the URL it came from. Throws <see cref="UpdateFailedException"/> if no source gives a file
    /// matching SHA256SUMS.txt (the file is then not left behind).
    /// </summary>
    public async Task<string> DownloadAsync(AppVersion version, string assetName, string destPath, CancellationToken ct = default)
    {
        var release = $"https://github.com/{Repo}/releases/download/v{version}/";

        // 测速: fetch the small SHA256SUMS.txt through every source at once; it is needed anyway.
        var probes = await Task.WhenAll(_sources.Select(async source =>
            (Source: source, Result: await TryFetchAsync(source + release + ChecksumsAsset, ct))));
        var ranked = probes.Where(p => p.Result is not null).OrderBy(p => p.Result!.Elapsed).ToList();
        if (ranked.Count == 0) throw new UpdateFailedException("GitHub 和所有镜像都连不上。");

        // Prefer GitHub's own checksums: a mirror could tamper with both the file and its checksum.
        var sums = (probes.Single(p => p.Source == Direct).Result ?? ranked[0].Result!).Body;
        if (!Sha256Sums.Parse(sums).TryGetValue(assetName, out var expected))
            throw new UpdateFailedException($"SHA256SUMS.txt 里没有 {assetName}。");

        var failures = new List<string>();
        foreach (var (source, _) in ranked)
        {
            var url = source + release + assetName;
            try
            {
                await transport.DownloadAsync(url, destPath, ct);
                if (await Sha256HexAsync(destPath, ct) == expected) return url;
                failures.Add($"{SourceName(source)}：SHA256 校验失败");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failures.Add($"{SourceName(source)}：{e.Message}");
            }
            File.Delete(destPath);
        }
        throw new UpdateFailedException("所有来源都下载失败：\n" + string.Join("\n", failures));
    }

    private async Task<TimedText?> TryFetchAsync(string url, CancellationToken ct)
    {
        try { return await transport.FetchTextAsync(url, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    private static async Task<string> Sha256HexAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
    }

    private static string NormalizeMirror(string mirror)
    {
        var m = mirror.Trim();
        return m.Length == 0 || m.EndsWith('/') ? m : m + "/";
    }

    private static string SourceName(string source) => source == Direct ? "GitHub 直连" : source;
}

public sealed class UpdateFailedException(string message) : Exception(message);

/// <summary>Parses SHA256SUMS.txt (<c>sha256sum</c> format: <c>&lt;hex&gt;  &lt;file name&gt;</c> per line).</summary>
public static class Sha256Sums
{
    public static IReadOnlyDictionary<string, string> Parse(string text)
    {
        var sums = new Dictionary<string, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2) sums[parts[1].Trim().TrimStart('*')] = parts[0].ToLowerInvariant();
        }
        return sums;
    }
}
