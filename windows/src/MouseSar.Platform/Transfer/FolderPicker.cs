using System.Runtime.InteropServices;

namespace MouseSar.Platform.Transfer;

/// <summary>Windows' "select folder" dialog. WinUI's own does not work in a program that runs as administrator, as with <see cref="FilePicker"/>.</summary>
public static class FolderPicker
{
    private const uint PickFolders = 0x20, ForceFileSystem = 0x40, NoChangeDir = 0x8, FileSystemPath = 0x80058000;

    /// <summary>Shows the dialog over <paramref name="owner"/> and blocks until it is closed; null when cancelled.</summary>
    public static string? Pick(nint owner, string title)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        try
        {
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | PickFolders | ForceFileSystem | NoChangeDir);
            dialog.SetTitle(title);
            if (dialog.Show(owner) != 0) return null;
            dialog.GetResult(out var picked);
            picked.GetDisplayName(FileSystemPath, out var path);
            try { return Marshal.PtrToStringUni(path); }
            finally { Marshal.FreeCoTaskMem(path); }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    [ComImport]
    [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog;

    /// <summary>IModalWindow and IFileDialog; what is not used stands only for its place.</summary>
    [ComImport]
    [Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes();
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder();
        void SetFolder();
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel();
        void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint form, out nint name);
    }
}
