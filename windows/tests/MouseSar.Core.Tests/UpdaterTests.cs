using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MouseSar.Core.Update;
using MouseSar.Update;

namespace MouseSar.Core.Tests;

public sealed class UpdaterTests : IDisposable
{
    private const string Latest = "https://github.com/bilixuesheng/mouse-sar/releases/latest/download/SHA256SUMS.txt";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "MouseSarTests", Guid.NewGuid().ToString("N"));
    private readonly FakeTransport _net = new();
    private readonly RSA _key = RSA.Create(2048);

    public UpdaterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _key.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Says that this version is the latest, through a source ("" = GitHub 直连, else a mirror prefix).</summary>
    private void Announce(string version, string source = "", int afterMs = 0, RSA? by = null)
    {
        var list = $"0000  MouseSar-{version}-win-x64-update.zip\n";
        _net.Texts[source + Latest] = (list, () => Task.Delay(afterMs));
        _net.Texts[source + Latest + ".sig"] = (Convert.ToBase64String(
            (by ?? _key).SignData(Encoding.UTF8.GetBytes(list), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) + "\n", () => Task.Delay(afterMs));
    }

    private Updater NewUpdater(params string[] mirrors) => new(_net, mirrors, _key.ExportSubjectPublicKeyInfoPem());

    [Theory]
    [InlineData("1.3.0", "1.2.9")]
    [InlineData("1.10.0", "1.9.0")]
    [InlineData("2.0.0", "1.99.99")]
    public async Task A_newer_release_is_reported(string released, string current)
    {
        Announce(released);

        Assert.Equal(released, (await NewUpdater().CheckForUpdateAsync(AppVersion.Parse(current)))?.Version.ToString());
    }

    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.4")]
    public async Task The_same_or_an_older_release_is_not_an_update(string released, string current)
    {
        Announce(released);

        Assert.Null(await NewUpdater().CheckForUpdateAsync(AppVersion.Parse(current)));
    }

    [Fact]
    public async Task A_mirror_is_enough_where_github_cannot_be_reached()
    {
        Announce("1.3.0", "https://ok.example/");

        Assert.Equal("1.3.0", (await NewUpdater("https://ok.example/").CheckForUpdateAsync(AppVersion.Parse("1.2.3")))?.Version.ToString());
    }

    [Fact]
    public async Task A_mirror_that_still_has_an_older_release_does_not_hide_the_new_one()
    {
        Announce("1.3.0", afterMs: 300);
        Announce("1.2.3", "https://stale.example/");

        Assert.Equal("1.3.0", (await NewUpdater("https://stale.example/").CheckForUpdateAsync(AppVersion.Parse("1.2.3")))?.Version.ToString());
    }

    [Fact]
    public async Task A_list_that_somebody_else_has_signed_is_not_taken()
    {
        using var other = RSA.Create(2048);
        Announce("9.9.9", "https://evil.example/", by: other);

        var e = await Assert.ThrowsAsync<UpdateFailedException>(() =>
            NewUpdater("https://evil.example/").CheckForUpdateAsync(AppVersion.Parse("1.2.3")));

        Assert.Contains("签名不对", e.Message);
    }

    [Fact]
    public async Task With_neither_github_nor_a_mirror_the_user_is_told_so()
    {
        var e = await Assert.ThrowsAsync<UpdateFailedException>(() =>
            NewUpdater("https://down.example/").CheckForUpdateAsync(AppVersion.Parse("1.2.3")));

        Assert.Contains("都连不上", e.Message);
    }

    [Fact]
    public async Task The_key_of_the_releases_is_one_that_lists_can_be_checked_with()
    {
        Announce("9.9.9");

        var e = await Assert.ThrowsAsync<UpdateFailedException>(() => new Updater(_net, []).CheckForUpdateAsync(AppVersion.Parse("1.2.3")));

        Assert.Contains("签名不对", e.Message); // it is signed for the key of this test
    }

    /// <summary>A program folder of version 1.2.9, and the packages of 1.3.0 for it.</summary>
    private (string Program, Release Release) Publish(Dictionary<string, string> before, Dictionary<string, string> after, params string[] own)
    {
        var program = Path.Combine(_dir, "Mouse SAR");
        foreach (var (name, content) in before)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(program, name))!);
            File.WriteAllText(Path.Combine(program, name), content);
        }
        var list = string.Concat(after.Select(file => $"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file.Value)))}  {file.Key}\n"));
        var packages = new Dictionary<string, byte[]>
        {
            ["MouseSar-1.3.0-win-x64-update.zip"] = Zip(own.Select(name => (name, after[name])).Append(("files.txt", list))),
            ["MouseSar-1.3.0-win-x64-portable.zip"] = Zip(after.Select(file => ("MouseSar/" + file.Key, file.Value))),
        };
        _net.Texts[Release + "SHA256SUMS.txt"] = ("", () => Task.CompletedTask);
        foreach (var (name, bytes) in packages) _net.Files[Release + name] = bytes;
        return (program, new Release(AppVersion.Parse("1.3.0"),
            packages.ToDictionary(p => p.Key, p => Convert.ToHexStringLower(SHA256.HashData(p.Value)))));
    }

    private static byte[] Zip(IEnumerable<(string Name, string Content)> files)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in files)
            {
                using var entry = new StreamWriter(zip.CreateEntry(name).Open());
                entry.Write(content);
            }
        }
        return bytes.ToArray();
    }

    private static Dictionary<string, string> Files(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllText);

    private static void SwapIn(string program) =>
        Swap.Into(program, Path.Combine(program, ".update", "new"), Path.Combine(program, ".update", "old"));

    [Fact]
    public async Task An_update_only_downloads_and_swaps_what_has_changed()
    {
        var (program, release) = Publish(
            before: new() { ["MouseSar.exe"] = "1.2.9", ["Assets/a.png"] = "a", ["runtime.dll"] = "same", ["mine.txt"] = "of the user" },
            after: new() { ["MouseSar.exe"] = "1.3.0", ["Assets/a.png"] = "a", ["Assets/b.png"] = "b", ["runtime.dll"] = "same" },
            own: ["MouseSar.exe", "Assets/a.png", "Assets/b.png"]);

        await NewUpdater().StageAsync(release, program);

        Assert.Equal(["Assets/b.png", "MouseSar.exe"], Files(Path.Combine(program, ".update", "new")).Keys.Order(StringComparer.Ordinal));
        Assert.Equal([Release + "MouseSar-1.3.0-win-x64-update.zip"], _net.Downloads);
        Assert.Equal("1.2.9", File.ReadAllText(Path.Combine(program, "MouseSar.exe"))); // it still runs

        SwapIn(program);
        Directory.Delete(Path.Combine(program, ".update"), recursive: true);
        Assert.Equal(new() { ["MouseSar.exe"] = "1.3.0", ["Assets/a.png"] = "a", ["Assets/b.png"] = "b", ["runtime.dll"] = "same", ["mine.txt"] = "of the user" },
            Files(program));
    }

    [Fact]
    public async Task What_the_small_package_does_not_have_comes_from_the_whole_one()
    {
        var (program, release) = Publish(
            before: new() { ["MouseSar.exe"] = "1.2.9", ["runtime.dll"] = "old" },
            after: new() { ["MouseSar.exe"] = "1.3.0", ["runtime.dll"] = "new" },
            own: ["MouseSar.exe"]);

        await NewUpdater().StageAsync(release, program);
        SwapIn(program);

        Assert.Equal("new", File.ReadAllText(Path.Combine(program, "runtime.dll")));
        Assert.Equal("1.3.0", File.ReadAllText(Path.Combine(program, "MouseSar.exe")));
    }

    [Fact]
    public async Task When_one_file_cannot_be_swapped_all_stay_as_they_were()
    {
        var before = new Dictionary<string, string> { ["a.dll"] = "old", ["c.dll"] = "old" };
        var (program, release) = Publish(before, after: new() { ["a.dll"] = "new", ["b.dll"] = "new", ["c.dll"] = "new" }, own: ["a.dll", "b.dll", "c.dll"]);
        await NewUpdater().StageAsync(release, program);
        Directory.CreateDirectory(Path.Combine(program, "b.dll")); // in the way

        Assert.ThrowsAny<IOException>(() => SwapIn(program));

        Directory.Delete(Path.Combine(program, "b.dll"));
        Directory.Delete(Path.Combine(program, ".update"), recursive: true);
        Assert.Equal(before, Files(program));
    }

    private const string Release = "https://github.com/bilixuesheng/mouse-sar/releases/download/v1.3.0/";
    private const string Asset = "MouseSar-1.3.0-win-x64-setup.exe";
    private static readonly byte[] Good = Encoding.UTF8.GetBytes("the real installer");
    private static readonly Release Published =
        new(AppVersion.Parse("1.3.0"), new Dictionary<string, string> { [Asset] = Convert.ToHexStringLower(SHA256.HashData(Good)) });

    private string Dest => Path.Combine(_dir, Asset);

    /// <summary>
    /// Serves the release from <paramref name="source"/> ("" = GitHub 直连, else a mirror prefix). It answers the
    /// <paramref name="place"/>th: once so many others have been downloaded from, however slow the machine is.
    /// </summary>
    private void Serve(string source, int place, byte[]? asset = null)
    {
        _net.Texts[source + Release + "SHA256SUMS.txt"] = ("", () => place == 0 ? Task.CompletedTask : _net.Tried[place - 1].Task);
        _net.Files[source + Release + Asset] = asset ?? Good;
    }

    [Fact]
    public async Task The_fastest_source_is_used_for_the_download()
    {
        Serve("", place: 2);
        Serve("https://slow.example/", place: 1);
        Serve("https://fast.example/", place: 0);

        var used = await new Updater(_net, ["https://slow.example/", "https://fast.example/"])
            .DownloadAsync(Published, Asset, Dest);

        Assert.Equal("https://fast.example/" + Release + Asset, used);
        Assert.Equal(["https://fast.example/" + Release + Asset], _net.Downloads);
        Assert.Equal(Good, File.ReadAllBytes(Dest));
    }

    [Fact]
    public async Task A_tampered_download_fails_verification_and_the_next_fastest_source_is_used()
    {
        Serve("", place: 2);
        Serve("https://evil.example/", place: 0, asset: Encoding.UTF8.GetBytes("malware"));
        Serve("https://ok.example/", place: 1);

        var used = await new Updater(_net, ["https://evil.example/", "https://ok.example/"])
            .DownloadAsync(Published, Asset, Dest);

        Assert.Equal("https://ok.example/" + Release + Asset, used);
        Assert.Equal(["https://evil.example/" + Release + Asset, "https://ok.example/" + Release + Asset], _net.Downloads);
        Assert.Equal(Good, File.ReadAllBytes(Dest));
    }

    [Fact]
    public async Task Unreachable_sources_are_skipped_and_mirror_prefixes_need_no_trailing_slash()
    {
        Serve("https://ok.example/", place: 0); // GitHub 直连 is unreachable

        var used = await new Updater(_net, ["https://down.example/", "https://ok.example"])
            .DownloadAsync(Published, Asset, Dest);

        Assert.Equal("https://ok.example/" + Release + Asset, used);
        Assert.Equal(["https://ok.example/" + Release + Asset], _net.Downloads);
    }

    [Fact]
    public async Task When_every_source_gives_a_bad_file_the_update_fails_and_nothing_is_left_behind()
    {
        Serve("", place: 1, asset: Encoding.UTF8.GetBytes("truncated"));
        Serve("https://evil.example/", place: 0, asset: Encoding.UTF8.GetBytes("malware"));

        await Assert.ThrowsAsync<UpdateFailedException>(() =>
            new Updater(_net, ["https://evil.example/"]).DownloadAsync(Published, Asset, Dest));

        Assert.Equal(2, _net.Downloads.Count);
        Assert.False(File.Exists(Dest));
    }

    [Fact]
    public async Task Without_custom_mirrors_github_and_the_built_in_mirrors_are_all_tried()
    {
        await Assert.ThrowsAsync<UpdateFailedException>(() =>
            new Updater(_net).DownloadAsync(Published, Asset, Dest));

        Assert.Equal(
            new[] { "" }.Concat(Updater.BuiltInMirrors).Select(m => m + Release + "SHA256SUMS.txt").Order(),
            _net.Fetched.Order());
    }

    private sealed class FakeTransport : IUpdateTransport
    {
        public Dictionary<string, (string Body, Func<Task> After)> Texts { get; } = new();
        public Dictionary<string, byte[]> Files { get; } = new();
        public List<string> Downloads { get; } = new();

        /// <summary>Done with the first download, the second and so on.</summary>
        public TaskCompletionSource[] Tried { get; } =
            [.. Enumerable.Range(0, 3).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];

        public List<string> Fetched { get; } = new();

        public async Task<string> FetchTextAsync(string url, CancellationToken ct)
        {
            lock (Fetched) Fetched.Add(url);
            if (!Texts.TryGetValue(url, out var text)) throw new HttpRequestException(url);
            await text.After().WaitAsync(ct);
            return text.Body;
        }

        public async Task DownloadAsync(string url, string path, IProgress<DownloadProgress>? progress, CancellationToken ct)
        {
            Downloads.Add(url);
            if (Downloads.Count <= Tried.Length) Tried[Downloads.Count - 1].SetResult();
            if (!Files.TryGetValue(url, out var bytes)) throw new HttpRequestException(url);
            await File.WriteAllBytesAsync(path, bytes, ct);
        }
    }
}
