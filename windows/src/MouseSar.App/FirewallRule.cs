using System.Diagnostics;

namespace MouseSar.App;

/// <summary>
/// Lets 手机端 reach the control port through Windows Defender Firewall: an inbound allow rule for this exe,
/// recreated at every start so it follows the exe when it moves (便携版). Needs administrator rights, which the
/// 电脑端 has by default; without them it silently does nothing and Windows may ask the user instead.
/// </summary>
internal static class FirewallRule
{
    private const string RuleName = "Mouse SAR";

    public static void Ensure(string exePath)
    {
        try
        {
            Netsh($"advfirewall firewall delete rule name=\"{RuleName}\"");
            Netsh($"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow program=\"{exePath}\" enable=yes profile=any");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private static void Netsh(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("netsh.exe", arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        });
        process?.StandardOutput.ReadToEnd();
        process?.WaitForExit(5000);
    }
}
