namespace MouseSar.Core.Update;

/// <summary>Release version <c>主.次.修订</c>, as in the <c>v1.2.3</c> release tags.</summary>
public sealed record AppVersion(int Major, int Minor, int Patch) : IComparable<AppVersion>
{
    /// <summary>Parses <c>1.2.3</c> or <c>v1.2.3</c>.</summary>
    public static AppVersion Parse(string text)
    {
        var parts = text.Trim().TrimStart('v', 'V').Split('.');
        if (parts.Length != 3) throw new FormatException($"Not a release version: {text}");
        return new(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]));
    }

    public static AppVersion From(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public int CompareTo(AppVersion? other) =>
        other is null ? 1 : (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
