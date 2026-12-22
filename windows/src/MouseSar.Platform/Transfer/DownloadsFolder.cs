using System.Runtime.InteropServices;

namespace MouseSar.Platform.Transfer;

/// <summary>The user's 下载 folder, wherever they moved it.</summary>
public static class DownloadsFolder
{
    private static readonly Guid Id = new("374DE290-123F-4565-9164-39C4925E467B");

    public static string Path
    {
        get
        {
            if (SHGetKnownFolderPath(Id, 0, 0, out var path) == 0)
            {
                try { return Marshal.PtrToStringUni(path)!; }
                finally { Marshal.FreeCoTaskMem(path); }
            }
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
}
