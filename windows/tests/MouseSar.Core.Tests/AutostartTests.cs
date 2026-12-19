using System.Xml.Linq;
using MouseSar.Core.Settings;

namespace MouseSar.Core.Tests;

public class AutostartTests
{
    private const string Exe = @"C:\Program Files\Mouse SAR\MouseSar.exe";
    private const string User = @"DESKTOP-1\alice";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private readonly FakeAutostartPort _port = new();
    private Autostart NewAutostart(string exe = Exe) => new(_port, exe, User);

    [Fact]
    public void Enabling_registers_a_logon_task_that_runs_this_exe_with_highest_privileges_and_no_uac()
    {
        NewAutostart().Enable();

        var task = XDocument.Parse(_port.RegisteredTaskXml!);
        var trigger = task.Descendants(Ns + "LogonTrigger").Single();
        Assert.Equal(User, trigger.Element(Ns + "UserId")?.Value);
        Assert.Equal("HighestAvailable", task.Descendants(Ns + "RunLevel").Single().Value);
        Assert.Equal("InteractiveToken", task.Descendants(Ns + "LogonType").Single().Value);
        Assert.Equal(Exe, task.Descendants(Ns + "Command").Single().Value);
        Assert.Equal(Autostart.LaunchArgument, task.Descendants(Ns + "Arguments").Single().Value);
        Assert.Equal(@"C:\Program Files\Mouse SAR", task.Descendants(Ns + "WorkingDirectory").Single().Value);
        Assert.True(new Autostart(_port, Exe, User).IsEnabled);
    }

    [Fact]
    public void The_task_is_never_killed_or_skipped_and_runs_at_normal_priority()
    {
        NewAutostart().Enable();

        var settings = XDocument.Parse(_port.RegisteredTaskXml!).Descendants(Ns + "Settings").Single();
        Assert.Equal("PT0S", settings.Element(Ns + "ExecutionTimeLimit")?.Value); // default would kill the app after 72 h
        Assert.Equal("false", settings.Element(Ns + "DisallowStartIfOnBatteries")?.Value);
        Assert.Equal("false", settings.Element(Ns + "StopIfGoingOnBatteries")?.Value);
        Assert.Equal("4", settings.Element(Ns + "Priority")?.Value); // default 7 is below normal
    }

    [Fact]
    public void Exe_paths_with_xml_special_characters_survive()
    {
        const string odd = @"D:\Tools & <stuff>\MouseSar.exe";
        NewAutostart(odd).Enable();

        Assert.Equal(odd, XDocument.Parse(_port.RegisteredTaskXml!).Descendants(Ns + "Command").Single().Value);
    }

    [Fact]
    public void Disabling_removes_the_task()
    {
        var autostart = NewAutostart();
        autostart.Enable();

        autostart.Disable();

        Assert.False(autostart.IsEnabled);
        Assert.Null(_port.RegisteredTaskXml);
    }

    [Fact]
    public void Startup_repoints_an_existing_task_at_the_current_exe_location()
    {
        NewAutostart(@"D:\old\MouseSar.exe").Enable();

        NewAutostart(@"E:\moved\MouseSar.exe").RefreshOnStartup();

        Assert.Equal(@"E:\moved\MouseSar.exe", XDocument.Parse(_port.RegisteredTaskXml!).Descendants(Ns + "Command").Single().Value);
    }

    [Fact]
    public void Startup_does_not_create_a_task_the_user_never_enabled()
    {
        NewAutostart().RefreshOnStartup();

        Assert.Null(_port.RegisteredTaskXml);
        Assert.Equal(0, _port.RegisterCalls);
    }
}

/// <summary>Fake 任务计划 port: remembers the one task definition instead of touching Windows.</summary>
public sealed class FakeAutostartPort : IAutostartPort
{
    public string? RegisteredTaskXml { get; private set; }
    public int RegisterCalls { get; private set; }

    public bool IsRegistered => RegisteredTaskXml is not null;

    public void Register(string taskXml)
    {
        RegisterCalls++;
        RegisteredTaskXml = taskXml;
    }

    public void Unregister() => RegisteredTaskXml = null;
}
