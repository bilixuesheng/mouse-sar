using System.Diagnostics;
using MouseSar.Platform.Transfer;

/// <summary>剪贴板互传: text both ways, files and a picture, with PowerShell as the other program at the clipboard.</summary>
internal static class ClipboardProbe
{
    public static bool Run()
    {
        Console.WriteLine("--- Clipboard");
        using var clipboard = new WindowsClipboard();
        using var changed = new AutoResetEvent(false);
        clipboard.Changed += () => changed.Set();

        const string text = "中文、emoji 🖱️\nsecond line";
        clipboard.WriteText(text);
        var ok = Check("writing raises Changed", changed.WaitOne(5000));
        ok &= Check("text comes back with Windows line ends", clipboard.Read().Text == text.Replace("\n", "\r\n"));
        ok &= Check("another program reads it", PowerShell("Get-Clipboard -Raw").Contains("second line"));

        changed.Reset();
        PowerShell("Set-Clipboard -Value 'from PowerShell'");
        ok &= Check("another program's text raises Changed", changed.WaitOne(5000));
        ok &= Check("another program's text", clipboard.Read() is { Text: "from PowerShell", Private: false });

        var file = Path.Combine(Path.GetTempPath(), "mouse sar probe 文件.txt");
        File.WriteAllText(file, "x");
        PowerShell($"Set-Clipboard -Path '{file}'");
        ok &= Check("copied files", clipboard.Read().Files is [var path] && path == file);

        PowerShell("Add-Type -AssemblyName System.Windows.Forms, System.Drawing; "
            + "[System.Windows.Forms.Clipboard]::SetImage((New-Object System.Drawing.Bitmap 20, 10))");
        var picture = clipboard.Read();
        var isPng = picture.Png is { Length: > 8 } png && png.AsSpan(1, 3).SequenceEqual("PNG"u8);
        ok &= Check("a picture as PNG", isPng);
        if (!isPng)
        {
            Console.WriteLine($"  read: text {picture.Text?.Length}, files {picture.Files?.Count}, png {picture.Png?.Length}; on the clipboard: "
                + PowerShell("Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.Clipboard]::GetDataObject().GetFormats() -join ', '").Trim());
        }

        PowerShell("Add-Type -AssemblyName System.Windows.Forms; $d = New-Object System.Windows.Forms.DataObject; $d.SetText('secret'); "
            + "$d.SetData('ExcludeClipboardContentFromMonitorProcessing', (New-Object System.IO.MemoryStream (,[byte[]](0,0,0,0)))); "
            + "[System.Windows.Forms.Clipboard]::SetDataObject($d, $true)");
        ok &= Check("a password manager's text is private", clipboard.Read() is { Text: "secret", Private: true });
        ok &= Check($"downloads folder {DownloadsFolder.Path}", Path.IsPathRooted(DownloadsFolder.Path));
        return ok;
    }

    private static bool Check(string what, bool ok)
    {
        Console.WriteLine($"{(ok ? "ok" : "FAILED")}: {what}");
        return ok;
    }

    private static string PowerShell(string command)
    {
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoProfile", "-STA", "-Command", command }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var problems = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (problems.Result.Length > 0) Console.WriteLine(problems.Result.Trim());
        return output;
    }
}
