using System.Diagnostics;
using System.Text;
using MouseSar.Core.Settings;

namespace MouseSar.App;

/// <summary>Real 任务计划 adapter: drives schtasks.exe. Registering a HighestAvailable task needs the app to be elevated.</summary>
internal sealed class SchtasksAutostartPort : IAutostartPort
{
    private const string TaskName = "Mouse SAR";

    public bool IsRegistered => Run("/Query", "/TN", TaskName).ExitCode == 0;

    public void Register(string taskXml)
    {
        var file = Path.Combine(Path.GetTempPath(), $"MouseSar-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks expects UTF-16 task XML.
            File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" + taskXml, Encoding.Unicode);
            Check(Run("/Create", "/TN", TaskName, "/XML", file, "/F"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    public void Unregister()
    {
        if (IsRegistered) Check(Run("/Delete", "/TN", TaskName, "/F"));
    }

    private static (int ExitCode, string Error) Run(params string[] args)
    {
        var info = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, error.Trim());
    }

    private static void Check((int ExitCode, string Error) result)
    {
        if (result.ExitCode != 0) throw new InvalidOperationException($"任务计划操作失败：{result.Error}");
    }
}
