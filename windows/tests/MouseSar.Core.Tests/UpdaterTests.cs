using System.Security.Cryptography;
using System.Text;
using MouseSar.Core.Update;

namespace MouseSar.Core.Tests;

public sealed class UpdaterTests : IDisposable
{
    private const string Api = "https://api.github.com/repos/bilixuesheng/mouse-sar/releases/latest";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "MouseSarTests", Guid.NewGuid().ToString("N"));
    private readonly FakeTransport _net = new();

    public UpdaterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData("v1.3.0", "1.2.9", "1.3.0")]
    [InlineData("v1.10.0", "1.9.0", "1.10.0")]
    [InlineData("v2.0.0", "1.99.99", "2.0.0")]
    public async Task A_newer_release_is_reported(string tag, string current, string expected)
    {
        _net.Texts[Api] = ($$"""{"url":"x","tag_name":"{{tag}}","assets":[{"name":"a"}]}""", TimeSpan.Zero);

        var latest = await new Updater(_net).CheckForUpdateAsync(AppVersion.Parse(current));

        Assert.Equal(expected, latest?.ToString());
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("v1.2.3", "1.2.4")]
    public async Task The_same_or_an_older_release_is_not_an_update(string tag, string current)
    {
        _net.Texts[Api] = ($$"""{"tag_name":"{{tag}}"}""", TimeSpan.Zero);

        Assert.Null(await new Updater(_net).CheckForUpdateAsync(AppVersion.Parse(current)));
    }

    private const string Release = "https://github.com/bilixuesheng/mouse-sar/releases/download/v1.3.0/";
    private const string Asset = "MouseSar-1.3.0-win-x64-setup.exe";
    private static readonly byte[] Good = Encoding.UTF8.GetBytes("the real installer");
    private static readonly string Sums =
        $"{Convert.ToHexStringLower(SHA256.HashData(Good))}  {Asset}\n0000  MouseSar-1.3.0-android.apk\n";

    private string Dest => Path.Combine(_dir, Asset);

    /// <summary>Serves the release from <paramref name="source"/> ("" = GitHub 直连, else a mirror prefix).</summary>
    private void Serve(string source, int probeMs, byte[]? asset = null)
    {
        _net.Texts[source + Release + "SHA256SUMS.txt"] = (Sums, TimeSpan.FromMilliseconds(probeMs));
        _net.Files[source + Release + Asset] = asset ?? Good;
    }

    [Fact]
    public async Task Before_the_first_release_the_user_is_told_so_instead_of_an_http_error()
    {
        _net.Missing.Add(Updater.LatestReleaseApi);

        var e = await Assert.ThrowsAsync<UpdateFailedException>(() => new Updater(_net).CheckForUpdateAsync(AppVersion.Parse("1.2.3")));

        Assert.Contains("还没有发布过", e.Message);
    }

    [Fact]
    public async Task The_fastest_source_is_used_for_the_download()
    {
        Serve("", probeMs: 500);
        Serve("https://slow.example/", probeMs: 200);
        Serve("https://fast.example/", probeMs: 50);

        var used = await new Updater(_net, ["https://slow.example/", "https://fast.example/"])
            .DownloadAsync(AppVersion.Parse("1.3.0"), Asset, Dest);

        Assert.Equal("https://fast.example/" + Release + Asset, used);
        Assert.Equal(["https://fast.example/" + Release + Asset], _net.Downloads);
        Assert.Equal(Good, File.ReadAllBytes(Dest));
    }

    [Fact]
    public async Task A_tampered_download_fails_verification_and_the_next_fastest_source_is_used()
    {
        Serve("", probeMs: 500);
        Serve("https://evil.example/", probeMs: 10, asset: Encoding.UTF8.GetBytes("malware"));
        Serve("https://ok.example/", probeMs: 80);

        var used = await new Updater(_net, ["https://evil.example/", "https://ok.example/"])
            .DownloadAsync(AppVersion.Parse("1.3.0"), Asset, Dest);

        Assert.Equal("https://ok.example/" + Release + Asset, used);
        Assert.Equal(["https://evil.example/" + Release + Asset, "https://ok.example/" + Release + Asset], _net.Downloads);
        Assert.Equal(Good, File.ReadAllBytes(Dest));
    }

    [Fact]
    public async Task A_mirror_cannot_vouch_for_its_own_tampered_file_when_github_is_reachable()
    {
        var malware = Encoding.UTF8.GetBytes("malware");
        Serve("", probeMs: 900);
        Serve("https://evil.example/", probeMs: 10, asset: malware);
        _net.Texts["https://evil.example/" + Release + "SHA256SUMS.txt"] =
            ($"{Convert.ToHexStringLower(SHA256.HashData(malware))}  {Asset}\n", TimeSpan.FromMilliseconds(10));

        var used = await new Updater(_net, ["https://evil.example/"]).DownloadAsync(AppVersion.Parse("1.3.0"), Asset, Dest);

        Assert.Equal(Release + Asset, used);
        Assert.Equal(Good, File.ReadAllBytes(Dest));
    }

    [Fact]
    public async Task Unreachable_sources_are_skipped_and_mirror_prefixes_need_no_trailing_slash()
    {
        Serve("https://ok.example/", probeMs: 300); // GitHub 直连 is unreachable

        var used = await new Updater(_net, ["https://down.example/", "https://ok.example"])
            .DownloadAsync(AppVersion.Parse("1.3.0"), Asset, Dest);

        Assert.Equal("https://ok.example/" + Release + Asset, used);
        Assert.Equal(["https://ok.example/" + Release + Asset], _net.Downloads);
    }

    [Fact]
    public async Task When_every_source_gives_a_bad_file_the_update_fails_and_nothing_is_left_behind()
    {
        Serve("", probeMs: 100, asset: Encoding.UTF8.GetBytes("truncated"));
        Serve("https://evil.example/", probeMs: 10, asset: Encoding.UTF8.GetBytes("malware"));

        await Assert.ThrowsAsync<UpdateFailedException>(() =>
            new Updater(_net, ["https://evil.example/"]).DownloadAsync(AppVersion.Parse("1.3.0"), Asset, Dest));

        Assert.Equal(2, _net.Downloads.Count);
        Assert.False(File.Exists(Dest));
    }

    [Fact]
    public async Task Without_custom_mirrors_github_and_the_built_in_mirrors_are_all_tried()
    {
        await Assert.ThrowsAsync<UpdateFailedException>(() =>
            new Updater(_net).DownloadAsync(AppVersion.Parse("1.3.0"), Asset, Dest));

        Assert.Equal(
            new[] { "" }.Concat(Updater.BuiltInMirrors).Select(m => m + Release + "SHA256SUMS.txt").Order(),
            _net.Fetched.Order());
    }

    private sealed class FakeTransport : IUpdateTransport
    {
        public Dictionary<string, (string Body, TimeSpan Elapsed)> Texts { get; } = new();
        public Dictionary<string, byte[]> Files { get; } = new();
        public List<string> Downloads { get; } = new();
        public List<string> Fetched { get; } = new();
        public HashSet<string> Missing { get; } = new();

        public Task<TimedText> FetchTextAsync(string url, CancellationToken ct)
        {
            lock (Fetched) Fetched.Add(url);
            if (Missing.Contains(url)) throw new FileNotFoundException(url);
            return Texts.TryGetValue(url, out var t)
                ? Task.FromResult(new TimedText(t.Body, t.Elapsed))
                : throw new HttpRequestException(url);
        }

        public async Task DownloadAsync(string url, string path, CancellationToken ct)
        {
            Downloads.Add(url);
            if (!Files.TryGetValue(url, out var bytes)) throw new HttpRequestException(url);
            await File.WriteAllBytesAsync(path, bytes, ct);
        }
    }
}
