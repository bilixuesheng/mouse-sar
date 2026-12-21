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
public sealed class JsonPairedDeviceStore(string path) : IPairedDeviceStore
{
    public IReadOnlyList<PairedDevice> Load()
    {
        try { return JsonSerializer.Deserialize<List<PairedDevice>>(File.ReadAllText(path)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public void Save(IReadOnlyList<PairedDevice> devices)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(devices, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}
