using System.Text.Json;

namespace MouseSar.Core.Pairing;

/// <summary>A 手机端 the user allowed to control this 电脑端, identified by its certificate fingerprint.</summary>
public sealed record PairedDevice(string Fingerprint, string Name, DateTimeOffset PairedAt);

/// <summary>Where the 已配对 手机端 list is kept between runs.</summary>
public interface IPairedDeviceStore
{
    IReadOnlyList<PairedDevice> Load();
    void Save(IReadOnlyList<PairedDevice> devices);
}

public sealed class InMemoryPairedDeviceStore(IEnumerable<PairedDevice>? devices = null) : IPairedDeviceStore
{
    private IReadOnlyList<PairedDevice> _devices = devices?.ToList() ?? [];

    public IReadOnlyList<PairedDevice> Load() => _devices;

    public void Save(IReadOnlyList<PairedDevice> devices) => _devices = devices.ToList();
}

/// <summary>JSON file store. A missing or broken file means no paired devices.</summary>
/// <param name="path">Asked for each time: the file may be moved.</param>
public sealed class JsonPairedDeviceStore(Func<string> path) : IPairedDeviceStore
{
    public JsonPairedDeviceStore(string path) : this(() => path) { }

    /// <summary>The list could not be written (its drive is gone, say); until the program ends it still counts. Unless handled, that throws.</summary>
    public event Action<Exception>? SaveFailed;

    public IReadOnlyList<PairedDevice> Load()
    {
        try { return JsonSerializer.Deserialize<List<PairedDevice>>(File.ReadAllText(path())) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public void Save(IReadOnlyList<PairedDevice> devices)
    {
        var target = Path.GetFullPath(path());
        var temp = target + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(devices, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && SaveFailed is not null) { SaveFailed(e); }
    }
}
