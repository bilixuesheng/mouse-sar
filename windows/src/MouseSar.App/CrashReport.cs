using System.Runtime.InteropServices;

namespace MouseSar.App;

/// <summary>
/// Makes failures visible: writes the exception to %LocalAppData%\MouseSar\crash.log and, for fatal ones, shows a
/// plain Win32 message box (which works even when the XAML UI never came up).
/// </summary>
internal static class CrashReport
{
    public static readonly string LogPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseSar", "crash.log");

    private static int _shown;

    /// <summary>Hooks every place an unhandled exception can surface. Call first thing at startup.</summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fatal(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write(e.Exception, "后台任务出错（已忽略）");
            e.SetObserved();
        };
    }

    /// <summary>Records a fatal error and tells the user, once.</summary>
    public static void Fatal(Exception? exception)
    {
        Write(exception, "崩溃");
        if (Interlocked.Exchange(ref _shown, 1) == 1) return;
        MessageBoxW(0,
            $"Mouse SAR 遇到错误，需要关闭：\n\n{exception?.Message}\n\n详细信息已保存到：\n{LogPath}",
            "Mouse SAR", 0x10 /* MB_ICONERROR */ | 0x40000 /* MB_TOPMOST */ | 0x10000 /* MB_SETFOREGROUND */);
    }

    public static void Write(Exception? exception, string what)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {what}\n{exception}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hwnd, string text, string caption, uint type);
}
