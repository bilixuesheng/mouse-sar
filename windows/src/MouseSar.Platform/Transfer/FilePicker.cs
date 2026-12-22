using System.Runtime.InteropServices;

namespace MouseSar.Platform.Transfer;

/// <summary>
/// The classic "open" dialog, for any number of files. The one that WinUI offers does not work in a program that runs
/// as administrator, and neither does dragging files from Explorer onto its window.
/// </summary>
public static class FilePicker
{
    private const int AllowMultiSelect = 0x200, Explorer = 0x80000, FileMustExist = 0x1000, NoChangeDir = 0x8, HideReadOnly = 0x4;

    /// <summary>Shows the dialog over <paramref name="owner"/> and blocks until it is closed; empty when cancelled.</summary>
    public static IReadOnlyList<string> Pick(nint owner, string title)
    {
        const int size = 64 * 1024;
        var buffer = Marshal.AllocHGlobal(size * 2);
        try
        {
            Marshal.WriteInt16(buffer, 0);
            var dialog = new OPENFILENAMEW
            {
                lStructSize = Marshal.SizeOf<OPENFILENAMEW>(),
                hwndOwner = owner,
                lpstrFilter = "所有文件\0*.*\0",
                lpstrFile = buffer,
                nMaxFile = size,
                lpstrTitle = title,
                Flags = AllowMultiSelect | Explorer | FileMustExist | NoChangeDir | HideReadOnly,
            };
            return GetOpenFileNameW(ref dialog) ? Parse(Marshal.PtrToStringUni(buffer, size)) : [];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>One file comes as its path; several as their folder and then their names; zero characters between, two at the end.</summary>
    public static IReadOnlyList<string> Parse(string answer)
    {
        var end = answer.IndexOf("\0\0", StringComparison.Ordinal);
        var parts = (end < 0 ? answer : answer[..end]).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 1 ? parts : [.. parts.Skip(1).Select(name => Path.Combine(parts[0], name))];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAMEW
    {
        public int lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public string? lpstrFilter;
        public nint lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public nint lpstrFile;
        public int nMaxFile;
        public nint lpstrFileTitle;
        public int nMaxFileTitle;
        public string? lpstrInitialDir;
        public string? lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string? lpstrDefExt;
        public nint lCustData;
        public nint lpfnHook;
        public string? lpTemplateName;
        public nint pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetOpenFileNameW(ref OPENFILENAMEW dialog);
}
