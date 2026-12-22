using MouseSar.Core.Protocol;
using MouseSar.Core.Settings;

namespace MouseSar.Core.Transfer;

/// <summary>
/// 浏览磁盘: what a 手机端 sees of this 电脑端's folders. Hidden and system files are left out, as is the 配置目录, and a path is
/// only ever one on a drive: no network shares, devices or alternate data streams.
/// </summary>
/// <param name="places">Usual folders such as 桌面, by name; those that are not there are left out.</param>
public sealed class PcFolders(IReadOnlyList<(string Name, string Path)> places)
{
    private static readonly EnumerationOptions Visible = new()
    {
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        IgnoreInaccessible = false, // else a folder that may not be opened looks empty
    };

    /// <summary>What is in the folder, or for an empty path the usual folders and the drives.</summary>
    public IEnumerable<PcEntry> List(string path)
    {
        if (path.Length > 0) return new DirectoryInfo(Full(path)).EnumerateFileSystemInfos("*", Visible)
            .Where(info => !info.Name.Equals(ConfigFolder.Name, StringComparison.OrdinalIgnoreCase)).Select(Describe);
        return places.Where(p => Directory.Exists(p.Path)).Select(p => new PcEntry(PcEntryKind.Place, p.Name, Path: p.Path)).Concat(Drives());
    }

    /// <summary>The path in full, if it is one a 手机端 may name.</summary>
    /// <exception cref="IOException">It is not; the message is for the user.</exception>
    public static string Full(string path)
    {
        if (IsPlain(path))
        {
            var full = Path.GetFullPath(path);
            if (IsPlain(full)) return full; // "C:\CON" can come out as a device
        }
        throw new IOException("这个路径不能用");
    }

    /// <summary>"C:\..." without a second colon, which would name an alternate data stream.</summary>
    public static bool IsOnDrive(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' && path.IndexOf(':', 2) < 0;

    private static bool IsPlain(string path) => !path.Contains('\0') && (OperatingSystem.IsWindows() ? IsOnDrive(path) : path.StartsWith('/'));

    private static PcEntry Describe(FileSystemInfo info)
    {
        var folder = info.Attributes.HasFlag(FileAttributes.Directory);
        return new PcEntry(folder ? PcEntryKind.Folder : PcEntryKind.File, info.Name,
            folder ? 0 : ((FileInfo)info).Length, new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds());
    }

    private static IEnumerable<PcEntry> Drives()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var drive in DriveInfo.GetDrives())
        {
            PcEntry entry;
            try
            {
                if (!drive.IsReady) continue; // a card reader without a card
                var name = drive.VolumeLabel is { Length: > 0 } label ? label : drive.DriveType switch
                {
                    DriveType.Removable => "U 盘",
                    DriveType.CDRom => "光盘",
                    DriveType.Network => "网络磁盘",
                    _ => "本地磁盘",
                };
                entry = new PcEntry(PcEntryKind.Drive, $"{name} ({drive.Name[..2]})", drive.AvailableFreeSpace, Path: drive.Name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            yield return entry;
        }
    }

    /// <summary>As many frames as it takes, each as full as may be.</summary>
    public static IEnumerable<FolderEntries> InFrames(IEnumerable<PcEntry> entries)
    {
        var (part, size) = (new List<PcEntry>(), 0);
        foreach (var entry in entries)
        {
            var more = ProtocolCodec.SizeOf(entry);
            if (size + more > MaxFrame)
            {
                yield return new FolderEntries(false, part);
                (part, size) = ([], 0);
            }
            part.Add(entry);
            size += more;
        }
        yield return new FolderEntries(true, part);
    }

    private const int MaxFrame = 60_000;
}
