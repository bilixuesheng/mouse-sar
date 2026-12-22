using System.Security.AccessControl;
using System.Security.Principal;
using MouseSar.Core.Settings;

namespace MouseSar.App;

/// <summary>The 配置目录 of this program.</summary>
internal static class Config
{
    public static readonly ConfigFolder Folder = new(
        AppContext.BaseDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseSar"), Protect);

    public static bool IsOnSystemDrive(string path) =>
        string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Outside the user's profile anyone who uses this computer could take its identity, or put a 手机端 of theirs on the list
    /// of those that may control it: only this user and administrators may open it.
    /// </summary>
    private static void Protect(string folder)
    {
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[]
                 {
                     WindowsIdentity.GetCurrent().User!,
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                     new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                 })
        {
            rules.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        try { new DirectoryInfo(folder).SetAccessControl(rules); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException) { /* a USB stick has no such rules */ }
    }
}
