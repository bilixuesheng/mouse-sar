using System.Xml.Linq;

namespace MouseSar.Core.Settings;

/// <summary>
/// 开机自启: a 任务计划 logon task that starts the 电脑端 with highest privileges, so it runs elevated without a UAC prompt.
/// The task itself is the source of truth for whether autostart is on.
/// </summary>
public sealed class Autostart(IAutostartPort port, string exePath, string userId)
{
    /// <summary>Command-line argument the task passes, so the app starts in the tray instead of showing its window.</summary>
    public const string LaunchArgument = "--autostart";

    public bool IsEnabled => port.IsRegistered;

    public void Enable() => port.Register(TaskXml());

    public void Disable() => port.Unregister();

    /// <summary>Re-registers an enabled task so it follows the exe if it was moved (e.g. 便携版).</summary>
    public void RefreshOnStartup()
    {
        if (port.IsRegistered) Enable();
    }

    private string TaskXml()
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var task = new XElement(ns + "Task", new XAttribute("version", "1.2"),
            new XElement(ns + "RegistrationInfo", new XElement(ns + "Description", "开机时启动 Mouse SAR 电脑端（最高权限，不弹 UAC）。")),
            new XElement(ns + "Triggers",
                new XElement(ns + "LogonTrigger",
                    new XElement(ns + "Enabled", "true"),
                    new XElement(ns + "UserId", userId))),
            new XElement(ns + "Principals",
                new XElement(ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(ns + "UserId", userId),
                    new XElement(ns + "LogonType", "InteractiveToken"),
                    new XElement(ns + "RunLevel", "HighestAvailable"))),
            new XElement(ns + "Settings",
                new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(ns + "StopIfGoingOnBatteries", "false"),
                new XElement(ns + "ExecutionTimeLimit", "PT0S"),
                new XElement(ns + "Priority", "4"),
                new XElement(ns + "Enabled", "true")),
            new XElement(ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(ns + "Exec",
                    new XElement(ns + "Command", exePath),
                    new XElement(ns + "Arguments", LaunchArgument),
                    new XElement(ns + "WorkingDirectory", DirectoryOf(exePath)))));
        return task.ToString();
    }

    /// <summary>The folder part of a Windows path; done by hand so it also works when tests run on Linux.</summary>
    private static string DirectoryOf(string path)
    {
        var i = path.LastIndexOfAny(['\\', '/']);
        return i < 0 ? "" : path[..i];
    }
}
