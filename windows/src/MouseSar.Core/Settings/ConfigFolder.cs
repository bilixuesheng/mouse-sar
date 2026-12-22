namespace MouseSar.Core.Settings;

/// <summary>
/// 配置目录: the folder with the settings, the 已配对 手机端 and this 电脑端's identity. In the user's profile unless the user
/// moves it, as they must when some software puts the system drive back to an old state at every start. Where it is then
/// stands in a file beside the program: one in the profile would be put back too.
/// </summary>
public sealed class ConfigFolder
{
    /// <summary>What it is called wherever it is moved to. A 手机端 that browses the disks is not shown it.</summary>
    public const string Name = "MouseSarData";

    public const string Settings = "settings.json", Identity = "identity.pfx", PairedDevices = "paired-devices.json";
    private static readonly string[] Kept = [Settings, Identity, PairedDevices];

    private readonly string _program;
    private readonly string _note;
    private readonly Action<string> _protect;

    /// <param name="program">The folder that the program is in.</param>
    /// <param name="usual">Where the configuration is unless it was moved.</param>
    /// <param name="protect">Keeps other users of this computer out of a folder that is not in the user's profile.</param>
    public ConfigFolder(string program, string usual, Action<string>? protect = null)
    {
        _program = System.IO.Path.GetFullPath(program);
        _note = System.IO.Path.Combine(_program, "config-folder.txt");
        _protect = protect ?? (_ => { });
        Path = Usual = System.IO.Path.GetFullPath(usual);
        if (Noted() is not { } noted) return;
        if (Directory.Exists(noted)) Path = noted;
        else Missing = noted;
    }

    /// <summary>The folder in use.</summary>
    public string Path { get; private set; }

    public string Usual { get; }

    /// <summary>The one in the program's own folder.</summary>
    public string Beside => System.IO.Path.Combine(_program, Name);

    /// <summary>The folder that should be in use but is not there (its drive is not, say): this time it is the usual one.</summary>
    public string? Missing { get; private set; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>The configuration folder for a place that the user picked: one of its own in there, unless they picked just that.</summary>
    public string In(string place)
    {
        place = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(place));
        return Same(place, Usual) || Same(System.IO.Path.GetFileName(place), Name) ? place : System.IO.Path.Combine(place, Name);
    }

    /// <summary>Whether the program or a configuration is in just this folder: files from elsewhere have no place among theirs.</summary>
    public bool IsOwn(string folder)
    {
        folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
        return Same(folder, System.IO.Path.TrimEndingDirectorySeparator(_program)) || Same(folder, Path) || Same(folder, Usual)
            || Same(System.IO.Path.GetFileName(folder), Name);
    }

    public static bool HasConfiguration(string folder) => Kept.Any(name => System.IO.File.Exists(System.IO.Path.Combine(folder, name)));

    /// <summary>Takes the configuration along to <paramref name="folder"/>, over any that is there, and uses it there from now on.</summary>
    /// <exception cref="IOException">It did not work, and all is as it was. So with <see cref="UnauthorizedAccessException"/>.</exception>
    public void MoveTo(string folder)
    {
        if (!Same(folder, Path))
        {
            Prepare(folder);
            foreach (var name in Kept)
            {
                var target = System.IO.Path.Combine(folder, name);
                if (System.IO.File.Exists(File(name))) System.IO.File.Copy(File(name), target, overwrite: true);
                else System.IO.File.Delete(target); // 手机端 that were paired with the other one are not with this
            }
        }
        Note(folder);
        Missing = null;
        if (Same(folder, Path)) return;
        var left = Path;
        Path = folder;
        try
        {
            foreach (var name in Kept) System.IO.File.Delete(System.IO.Path.Combine(left, name));
            if (Same(System.IO.Path.GetFileName(left), Name) && !Directory.EnumerateFileSystemEntries(left).Any()) Directory.Delete(left);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a copy that nobody uses stays */ }
    }

    /// <summary>From the next start on, uses the configuration that is in <paramref name="folder"/> already.</summary>
    /// <exception cref="IOException">It did not work, and all is as it was. So with <see cref="UnauthorizedAccessException"/>.</exception>
    public void UseNextTime(string folder)
    {
        Prepare(folder);
        Note(folder);
    }

    private void Prepare(string folder)
    {
        Directory.CreateDirectory(folder);
        if (!Same(folder, Usual)) _protect(folder);
    }

    private string? Noted()
    {
        try
        {
            var text = System.IO.File.ReadAllText(_note).Trim();
            return text.Length == 0 ? null : System.IO.Path.GetFullPath(text, _program);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private void Note(string folder)
    {
        if (Same(folder, Usual)) System.IO.File.Delete(_note);
        // Within the program's folder without where that is: it may be moved, or its drive get another letter.
        else System.IO.File.WriteAllText(_note, Same(folder, Beside) ? Name : folder);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
