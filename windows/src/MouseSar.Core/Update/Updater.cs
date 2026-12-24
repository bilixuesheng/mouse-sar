using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MouseSar.Core.Update;

/// <summary>A release on GitHub, and the SHA-256 that its signed list gives for each of its files.</summary>
public sealed record Release(AppVersion Version, IReadOnlyDictionary<string, string> Sha256);

/// <summary>
/// 更新器: checks GitHub Releases for a newer version and puts what is different in it beside the program, while that runs.
/// MouseSar.Updater then only has to rename those few files. All of it also works through a mirror alone, and none has to
/// be trusted: the release's list of files is signed. See docs/adr/0004-update-by-changed-files.md.
/// </summary>
/// <param name="mirrors">Mirror URL prefixes (the GitHub URL is appended); null = <see cref="BuiltInMirrors"/>.</param>
/// <param name="key">The public key that the list is signed for (PEM); null = that of the releases.</param>
public sealed partial class Updater(IUpdateTransport transport, IEnumerable<string>? mirrors = null, string? key = null)
{
    public const string Repo = "bilixuesheng/mouse-sar";
    public const string LatestList = $"https://github.com/{Repo}/releases/latest/download/{ListAsset}";
    public const string ListAsset = "SHA256SUMS.txt";

    /// <summary>After the URL of the list: that of its signature (RSA with SHA-256, in Base64).</summary>
    public const string SignatureSuffix = ".sig";

    /// <summary>In the program's folder: what an update needs while it is made. Whoever may not change the program cannot change this.</summary>
    public const string StageFolder = ".update";

    /// <summary>The program that swaps the files once Mouse SAR has ended. It runs from the <see cref="StageFolder"/>.</summary>
    public const string SwapProgram = "MouseSar.Updater.exe";

    /// <summary>What that one starts Mouse SAR with afterwards.</summary>
    public const string LaunchArgument = "--updated";

    /// <summary>Public GitHub download accelerators, used unless the user sets their own list.</summary>
    public static readonly IReadOnlyList<string> BuiltInMirrors =
    [
        "https://gh-proxy.com/",
        "https://gh-proxy.org/",
        "https://cdn.gh-proxy.org/",
        "https://edgeone.gh-proxy.org/",
        "https://hk.gh-proxy.org/",
        "https://gh.monlor.com/",
        "https://gitproxy.mrhjx.cn/",
        "https://fastgit.cc/",
        "https://github.ednovas.xyz/",
        "https://ghproxy.monkeyray.net/",
        "https://gh.nxnow.top/",
        "https://ghfile.geekertao.top/",
        "https://ghproxy.net/",
    ];

    private const string Direct = "";

    /// <summary>Once one source has said which release is the latest: how long the others may take, as a mirror may still have an older one.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private readonly string _key = key ?? ReleaseKey();

    private readonly IReadOnlyList<string> _sources =
        new[] { Direct }.Concat((mirrors ?? BuiltInMirrors).Select(NormalizeMirror).Where(m => m != Direct))
            .Distinct().ToList();

    /// <summary>The latest release if it is newer than <paramref name="current"/>, else null.</summary>
    /// <exception cref="UpdateFailedException">Neither GitHub nor a mirror gives a list with the right signature.</exception>
    public async Task<Release?> CheckForUpdateAsync(AppVersion current, CancellationToken ct = default)
    {
        Release? latest = null;
        var forged = false;
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await foreach (var answer in Task.WhenEach(_sources.Select(source => AskAsync(source, enough.Token))).WithCancellation(enough.Token))
            {
                var (release, isForged) = await answer;
                forged |= isForged;
                if (release is null) continue;
                if (latest is null) enough.CancelAfter(Patience);
                if (latest is null || release.Version.CompareTo(latest.Version) > 0) latest = release;
            }
        }
        catch (OperationCanceledException) when (latest is not null && !ct.IsCancellationRequested) { /* long enough */ }
        if (latest is null)
        {
            throw new UpdateFailedException(forged
                ? "收到的发布清单签名不对，没有采用。" : "连不上 GitHub，镜像也都连不上。可以换一个更新镜像再试。");
        }
        return latest.Version.CompareTo(current) > 0 ? latest : null;
    }

    private async Task<(Release? Release, bool Forged)> AskAsync(string source, CancellationToken ct)
    {
        try
        {
            var texts = await Task.WhenAll(
                transport.FetchTextAsync(source + LatestList, ct), transport.FetchTextAsync(source + LatestList + SignatureSuffix, ct));
            // Something else than a list, such as the error page of a mirror, is no forgery.
            return IsSigned(texts[0], texts[1]) ? (Read(texts[0]), false) : (null, texts[0].Contains("MouseSar-"));
        }
        catch (Exception e) when (e is not OperationCanceledException) { return (null, false); }
    }

    private bool IsSigned(string list, string signature)
    {
        var bytes = new byte[signature.Length];
        if (!Convert.TryFromBase64String(signature.Trim(), bytes, out var length)) return false;
        using var rsa = RSA.Create();
        rsa.ImportFromPem(_key);
        return rsa.VerifyData(Encoding.UTF8.GetBytes(list), bytes.AsSpan(0, length), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    /// <summary>The names of its files say which version it is, so that the signature covers that too.</summary>
    private static Release Read(string list)
    {
        var files = Sha256Sums.Parse(list);
        return new Release(files.Keys.Select(name => FileOfRelease().Match(name)).Where(match => match.Success)
            .Select(match => AppVersion.Parse(match.Groups[1].Value)).First(), files);
    }

    [GeneratedRegex(@"^MouseSar-(\d+\.\d+\.\d+)-")]
    private static partial Regex FileOfRelease();

    /// <summary>protocol/release-key.pem: the public half of the key that the APK is signed with.</summary>
    private static string ReleaseKey()
    {
        using var key = new StreamReader(typeof(Updater).Assembly.GetManifestResourceStream("release-key.pem")!);
        return key.ReadToEnd();
    }

    /// <summary>
    /// Gets the files of <paramref name="release"/> that are not the same in <paramref name="program"/> into the
    /// <see cref="StageFolder"/> there. Nearly always those are only Mouse SAR's own, which come in a small package; the rest
    /// (.NET and WinUI, most of it by far) is only downloaded when it has changed too.
    /// </summary>
    /// <exception cref="UpdateFailedException">No source gives what the release has.</exception>
    public async Task StageAsync(Release release, string program, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        var stage = Path.Combine(program, StageFolder);
        if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        var fresh = Directory.CreateDirectory(Path.Combine(stage, "new")).FullName;

        var package = Path.Combine(stage, "package.zip");
        await DownloadAsync(release, $"MouseSar-{release.Version}-win-x64-update.zip", package, progress, ct);
        IReadOnlyDictionary<string, string> files;
        List<string> changed;
        using (var own = ZipFile.OpenRead(package))
        {
            using (var list = new StreamReader(own.GetEntry("files.txt")!.Open())) files = Sha256Sums.Parse(await list.ReadToEndAsync(ct));
            changed = files.AsParallel().Where(file => !IsThere(Path.Combine(program, file.Key), file.Value)).Select(file => file.Key).ToList();
            if (Extract(own, "", changed, files, fresh)) return;
        }
        await DownloadAsync(release, $"MouseSar-{release.Version}-win-x64-portable.zip", package, progress, ct);
        using var all = ZipFile.OpenRead(package);
        if (!Extract(all, "MouseSar/", changed, files, fresh)) throw new UpdateFailedException("更新包不完整。");
    }

    /// <summary>False if they are not all in there.</summary>
    private static bool Extract(
        ZipArchive zip, string root, List<string> wanted, IReadOnlyDictionary<string, string> files, string target)
    {
        var entries = zip.Entries.ToDictionary(entry => entry.FullName.Replace('\\', '/'));
        if (!wanted.All(name => entries.ContainsKey(root + name))) return false;
        foreach (var name in wanted)
        {
            var path = Path.Combine(target, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entries[root + name].ExtractToFile(path);
            if (!IsThere(path, files[name])) throw new UpdateFailedException($"更新包里的 {name} 不对。");
        }
        return true;
    }

    private static bool IsThere(string path, string sha256)
    {
        if (!File.Exists(path)) return false;
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file)) == sha256;
    }

    /// <summary>
    /// Downloads <paramref name="assetName"/> to <paramref name="destPath"/> from GitHub or a mirror, whichever answers first;
    /// from the next one if that gives something else than the release has. Returns the URL it came from.
    /// </summary>
    /// <exception cref="UpdateFailedException">None of them does; the file is then not left behind.</exception>
    public async Task<string> DownloadAsync(
        Release release, string assetName, string destPath, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        if (!release.Sha256.TryGetValue(assetName, out var expected))
            throw new UpdateFailedException($"版本 {release.Version} 里没有 {assetName}。");
        var root = $"https://github.com/{Repo}/releases/download/v{release.Version}/";

        // 测速: a small file through every source at once. Those that do not answer are not waited for while another works.
        var failures = new List<string>();
        await foreach (var probe in Task.WhenEach(_sources.Select(source => ProbeAsync(source, root + ListAsset, ct))).WithCancellation(ct))
        {
            if (await probe is not { } source) continue;
            var url = source + root + assetName;
            try
            {
                await transport.DownloadAsync(url, destPath, progress, ct);
                if (IsThere(destPath, expected)) return url;
                failures.Add($"{SourceName(source)}：SHA256 校验失败");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failures.Add($"{SourceName(source)}：{e.Message}");
            }
            File.Delete(destPath);
        }
        throw new UpdateFailedException(failures.Count == 0
            ? "GitHub 和所有镜像都连不上。" : "所有来源都下载失败：\n" + string.Join("\n", failures));
    }

    /// <summary>The source, once it has answered; null if it does not.</summary>
    private async Task<string?> ProbeAsync(string source, string url, CancellationToken ct)
    {
        try
        {
            await transport.FetchTextAsync(source + url, ct);
            return source;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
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
