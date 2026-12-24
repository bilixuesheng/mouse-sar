using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace MouseSar.Update;

/// <summary>
/// Run by Mouse SAR (MainWindow.Update.cs) just before it ends, from the .update folder in its own: waits for it, swaps the
/// files that are ready in there, and starts it again, the new one or else the old one.
/// </summary>
internal static class Program
{
    /// <param name="arguments">The process id of Mouse SAR.</param>
    private static void Main(string[] arguments)
    {
        var stage = Path.GetDirectoryName(typeof(Program).Assembly.Location)!;
        var program = Path.GetDirectoryName(stage)!;
        var app = Path.Combine(program, "MouseSar.exe");
        try
        {
            WaitFor(int.Parse(arguments[0]));
            Swap.Into(program, Path.Combine(stage, "new"), Path.Combine(stage, "old"));
            TellWindows(program, app);
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(stage, "problem.txt"), e.Message);
        }
        Process.Start(new ProcessStartInfo(app, "--updated") { UseShellExecute = false, WorkingDirectory = program });
    }

    private static void WaitFor(int id)
    {
        try
        {
            using var app = Process.GetProcessById(id);
            if (!app.WaitForExit(10_000)) app.Kill();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { /* it has ended already */ }
    }

    /// <summary>The list of installed programs shows the version that the installer noted. A 便携版 is not on it.</summary>
    private static void TellWindows(string program, string app)
    {
        // The AppId in windows/installer/MouseSar.iss.
        using var entry = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{3C039281-6206-45CF-B8AC-17F0BCD39C44}_is1", writable: true);
        if (entry?.GetValue("InstallLocation") is not string installed) return;
        if (!string.Equals(installed.TrimEnd('\\'), program, StringComparison.OrdinalIgnoreCase)) return;
        var version = new Version(FileVersionInfo.GetVersionInfo(app).FileVersion).ToString(3);
        entry.SetValue("DisplayVersion", version);
        entry.SetValue("DisplayName", $"Mouse SAR {version}");
    }
}
