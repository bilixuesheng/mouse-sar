using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace MouseSar.App;

/// <summary>The Mouse SAR icon (Assets\MouseSar.ico, drawn from assets/icon/mouse-sar.svg) for windows and the tray.</summary>
internal static class AppIcon
{
    public static readonly string Path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "MouseSar.ico");

    /// <summary>Puts the icon on a window's title bar and taskbar button.</summary>
    public static void Apply(AppWindow window)
    {
        if (File.Exists(Path)) window.SetIcon(Path);
    }

    /// <summary>A small (tray-sized) icon handle; falls back to the generic application icon.</summary>
    public static nint LoadSmall()
    {
        var size = GetSystemMetrics(49 /* SM_CXSMICON */);
        var icon = File.Exists(Path) ? LoadImageW(0, Path, 1 /* IMAGE_ICON */, size, size, 0x10 /* LR_LOADFROMFILE */) : 0;
        return icon != 0 ? icon : LoadIconW(0, 32512 /* IDI_APPLICATION */);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImageW(nint instance, string name, uint type, int cx, int cy, uint load);

    [DllImport("user32.dll")] private static extern nint LoadIconW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
}
