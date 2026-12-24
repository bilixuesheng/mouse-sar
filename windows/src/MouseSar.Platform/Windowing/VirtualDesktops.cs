using System.Runtime.InteropServices;

namespace MouseSar.Platform.Windowing;

/// <summary>Tells the windows on another virtual desktop from the others that are not shown. One for each look at the windows.</summary>
internal sealed class VirtualDesktops
{
    private const int CloakedByShell = 2;

    private readonly Lazy<IVirtualDesktopManager?> _manager = new(() =>
    {
        try { return (IVirtualDesktopManager)new VirtualDesktopManager(); }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; } // the shell is not running
    });

    public bool IsOnAnother(nint hwnd) =>
        WindowNative.Cloak(hwnd) == CloakedByShell && _manager.Value is { } manager
        && manager.IsWindowOnCurrentVirtualDesktop(hwnd, out var current) == 0 && !current
        && manager.GetWindowDesktopId(hwnd, out var desktop) == 0 && desktop != Guid.Empty;

    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManager;

    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint window, [MarshalAs(UnmanagedType.Bool)] out bool current);
        [PreserveSig] int GetWindowDesktopId(nint window, out Guid desktop);
        [PreserveSig] int MoveWindowToDesktop(nint window, in Guid desktop);
    }
}
