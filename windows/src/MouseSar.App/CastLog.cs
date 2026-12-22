namespace MouseSar.App;

/// <summary>What 投屏 did, in %LocalAppData%\MouseSar\cast.log: which encoder and graphics card, and what went wrong.</summary>
internal static class CastLog
{
    private const int MaxBytes = 256 * 1024;
    private static readonly Lock Gate = new();

    public static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(CrashReport.LogPath)!, "cast.log");

    public static void Write(string message, Exception? exception)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                if (new FileInfo(Path) is { Exists: true, Length: > MaxBytes }) File.Delete(Path);
                File.AppendAllText(Path, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}\n{(exception is null ? "" : exception + "\n")}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
