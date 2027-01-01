using System.Text.Json;
using MouseSar.Core.Protocol;

namespace MouseSar.Core.Settings;

/// <summary>电脑端 settings persisted as JSON. A missing or broken file means defaults.</summary>
public sealed record PcSettings
{
    public int Port { get; init; } = ProtocolCodec.DefaultPort;

    /// <summary>接收弹窗消息; when off, 手机端 are told the popup was rejected.</summary>
    public bool ReceivePopups { get; init; } = true;

    /// <summary>单独控制预览: show a small live picture of a window while a 手机端 controls it alone.</summary>
    public bool WindowPreview { get; init; } = true;

    /// <summary>后台点击: 独立光标 click without moving the system cursor, where the program allows it.</summary>
    public bool BackgroundClicks { get; init; }

    /// <summary>鼠标换装: this PC's own system cursor looks like a 独立光标, streak and sway included.</summary>
    public bool DressMouse { get; init; }

    /// <summary>浏览磁盘: paired 手机端 may look through the folders here, take files and put files there.</summary>
    public bool BrowseFolders { get; init; }

    /// <summary>接收文件夹 that the user chose; null = the usual one. <see cref="ReceiveFolderOr"/> reads it.</summary>
    public string? ReceiveFolder { get; init; }

    /// <summary>The 接收文件夹; <paramref name="usual"/> when none was chosen or the stored text is no full path.</summary>
    public string ReceiveFolderOr(string usual) => Path.IsPathFullyQualified(ReceiveFolder ?? "") ? ReceiveFolder! : usual;

    /// <summary>Started by the user, it only appears in the tray, as it always does when Windows starts it (开机自启).</summary>
    public bool StartInTray { get; init; }

    /// <summary>一键断开 hotkey, as text like "Ctrl+Alt+Shift+D"; <see cref="DisconnectHotkey"/> parses it.</summary>
    public string DisconnectAllHotkey { get; init; } = Hotkey.DisconnectAllDefault.ToString();

    /// <summary>The 一键断开 hotkey; the default when the stored text is not a valid hotkey.</summary>
    public Hotkey DisconnectHotkey() =>
        Hotkey.TryParse(DisconnectAllHotkey, out var hotkey) ? hotkey : Hotkey.DisconnectAllDefault;

    /// <summary>更新器 mirror URL prefixes set by the user; null = the built-in list.</summary>
    public IReadOnlyList<string>? UpdateMirrors { get; init; }

    public PcSettings WithPort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        return this with { Port = port };
    }

    public static PcSettings Load(string path)
    {
        try
        {
            var loaded = JsonSerializer.Deserialize<PcSettings>(File.ReadAllText(path)) ?? new();
            return loaded.WithPort(loaded.Port); // validates
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentOutOfRangeException)
        {
            return new();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
