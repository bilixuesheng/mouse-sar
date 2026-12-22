namespace MouseSar.Core.Transfer;

/// <summary>Where received files go: a name from another device is only a suggestion, never a path.</summary>
public static class ReceivedFiles
{
    private const int MaxNameLength = 150;
    private const string Fallback = "文件";

    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(0, 10).SelectMany(i => (string[])[$"COM{i}", $"LPT{i}"])];

    /// <summary>Makes any text a name that is good for a file on Windows, inside the folder it is put in.</summary>
    public static string SafeName(string name)
    {
        var last = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        // Control characters, and the invisible ones that turn text around to make "exe.txt" of "txt.exe".
        var clean = new string([.. last.Select(c => "<>:\"|?*".Contains(c) ? '_' : c).Where(c =>
            !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)]).Trim().TrimEnd('.', ' ');
        var extension = Path.GetExtension(clean);
        if (extension.Length > 20) extension = "";
        var stem = clean[..^extension.Length];
        if (stem.Length > MaxNameLength) stem = stem[..(char.IsHighSurrogate(stem[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength)].TrimEnd();
        if (stem.Length == 0) stem = Fallback;
        // "CON", but also "con.txt" and "con.tar.gz", mean a device to Windows.
        if (Reserved.Contains(stem.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase)) stem = "_" + stem;
        return stem + extension;
    }

    /// <summary>Gives a finished file its name in <paramref name="folder"/>, with a number if the name is taken. Returns the path.</summary>
    public static string MoveIntoPlace(string file, string folder, string name)
    {
        var safe = SafeName(name);
        var (stem, extension) = (Path.GetFileNameWithoutExtension(safe), Path.GetExtension(safe));
        for (var i = 0; ; i++)
        {
            var path = Path.Combine(folder, i == 0 ? safe : $"{stem} ({i}){extension}");
            if (Path.Exists(path)) continue;
            try
            {
                File.Move(file, path, overwrite: false);
                return path;
            }
            catch (IOException) when (File.Exists(file) && Path.Exists(path) && i < 10_000)
            {
                // Another file took this name just now.
            }
        }
    }
}
