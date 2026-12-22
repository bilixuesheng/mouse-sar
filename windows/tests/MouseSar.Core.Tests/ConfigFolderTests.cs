using MouseSar.Core.Settings;

namespace MouseSar.Core.Tests;

public sealed class ConfigFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "MouseSarTests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _protected = [];

    public ConfigFolderTests() => Directory.CreateDirectory(ProgramFolder);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string ProgramFolder => Path.Combine(_dir, "program");
    private string Usual => Path.Combine(_dir, "profile", "MouseSar");
    private string Elsewhere => Path.Combine(_dir, "elsewhere", ConfigFolder.Name);

    /// <summary>What the program sees when it starts.</summary>
    private ConfigFolder Start() => new(ProgramFolder, Usual, _protected.Add);

    private static void Write(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }

    private static string[] In(string folder) =>
        Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Select(f => $"{Path.GetFileName(f)}={File.ReadAllText(f)}").Order()] : [];

    [Fact]
    public void Is_in_the_profile_unless_it_was_moved()
    {
        var config = Start();

        Assert.Equal(Usual, config.Path);
        Assert.Null(config.Missing);
        Assert.Equal(Path.Combine(Usual, "settings.json"), config.File(ConfigFolder.Settings));
    }

    [Fact]
    public void Moves_beside_the_program_with_all_that_is_in_it_and_is_found_there_next_time()
    {
        Write(Usual, "settings.json", "S");
        Write(Usual, "identity.pfx", "I");
        Write(Usual, "paired-devices.json", "P");
        Write(Usual, "cast.log", "L");
        var config = Start();

        config.MoveTo(config.Beside);

        Assert.Equal(["identity.pfx=I", "paired-devices.json=P", "settings.json=S"], In(config.Beside));
        Assert.Equal(["cast.log=L"], In(Usual)); // nothing that matters stays behind
        Assert.Equal(config.Beside, config.Path);
        Assert.Equal(config.Beside, Start().Path);
        Assert.Equal([config.Beside], _protected);
    }

    [Fact]
    public void Is_found_beside_the_program_after_the_program_s_folder_was_moved()
    {
        Write(Usual, "settings.json", "S");
        Start().MoveTo(Start().Beside);

        var moved = Path.Combine(_dir, "another drive");
        Directory.Move(ProgramFolder, moved);
        var config = new ConfigFolder(moved, Usual);
        Directory.CreateDirectory(ProgramFolder);

        Assert.Equal(["settings.json=S"], In(config.Path));
        Assert.Equal(Path.Combine(moved, ConfigFolder.Name), config.Path);
    }

    [Fact]
    public void Survives_the_system_drive_being_put_back()
    {
        Write(Usual, "settings.json", "old");
        Start().MoveTo(Start().Beside);
        Write(Start().Path, "settings.json", "new");

        Write(Usual, "settings.json", "old"); // as it was before the move

        Assert.Equal(["settings.json=new"], In(Start().Path));
    }

    [Fact]
    public void Goes_back_to_the_profile_without_a_trace()
    {
        Write(Usual, "settings.json", "S");
        var config = Start();
        config.MoveTo(config.Beside);

        config.MoveTo(config.Usual);

        Assert.Equal(["settings.json=S"], In(Usual));
        Assert.Empty(Directory.EnumerateFileSystemEntries(ProgramFolder));
        Assert.Equal(Usual, Start().Path);
    }

    [Fact]
    public void Gets_a_folder_of_its_own_in_the_place_that_was_picked()
    {
        var config = Start();

        Assert.Equal(Elsewhere, config.In(Path.Combine(_dir, "elsewhere")));
        Assert.Equal(Elsewhere, config.In(Elsewhere + Path.DirectorySeparatorChar)); // picked itself
        Assert.Equal(config.Beside, config.In(ProgramFolder));
        Assert.Equal(Usual, config.In(Usual));
    }

    [Fact]
    public void Knows_the_folders_that_are_not_for_other_files()
    {
        var config = new ConfigFolder(ProgramFolder + Path.DirectorySeparatorChar, Usual); // as .NET names it

        Assert.True(config.IsOwn(ProgramFolder));
        Assert.True(config.IsOwn(Usual));
        Assert.True(config.IsOwn(Elsewhere)); // another configuration
        Assert.False(config.IsOwn(Path.Combine(ProgramFolder, "received")));
        Assert.False(config.IsOwn(Path.Combine(_dir, "elsewhere")));
    }

    [Fact]
    public void Replaces_another_configuration_whole()
    {
        Write(Elsewhere, "settings.json", "theirs");
        Write(Elsewhere, "paired-devices.json", "their phones");
        Write(Usual, "settings.json", "mine");
        Assert.True(ConfigFolder.HasConfiguration(Elsewhere));

        Start().MoveTo(Elsewhere);

        Assert.Equal(["settings.json=mine"], In(Elsewhere)); // not their phones
    }

    [Fact]
    public void Or_uses_it_as_it_is_from_the_next_start_on()
    {
        Write(Elsewhere, "settings.json", "theirs");
        Write(Usual, "settings.json", "mine");
        var config = Start();

        config.UseNextTime(Elsewhere);

        Assert.Equal(Usual, config.Path); // what runs goes on with its own
        Assert.Equal(["settings.json=mine"], In(Usual));
        Assert.Equal(["settings.json=theirs"], In(Start().Path));
    }

    [Fact]
    public void Says_when_the_folder_is_not_there_and_finds_it_once_it_is_back()
    {
        Write(Usual, "settings.json", "S");
        Start().MoveTo(Elsewhere);
        Directory.Move(Path.Combine(_dir, "elsewhere"), Path.Combine(_dir, "unplugged"));

        var without = Start();
        Assert.Equal((Usual, Elsewhere), (without.Path, without.Missing));

        Directory.Move(Path.Combine(_dir, "unplugged"), Path.Combine(_dir, "elsewhere"));
        Assert.Equal((Elsewhere, null), (Start().Path, Start().Missing));
    }

    [Fact]
    public void Gives_up_a_folder_that_is_not_there_when_asked_for_the_usual_one()
    {
        Start().MoveTo(Elsewhere);
        Directory.Delete(Elsewhere);
        var config = Start();

        config.MoveTo(config.Usual);

        Assert.Null(config.Missing);
        Assert.Null(Start().Missing);
    }

    [Fact]
    public void Stays_where_it_is_when_it_cannot_be_moved()
    {
        Write(Usual, "settings.json", "S");
        Write(_dir, "a file", "");
        var config = Start();

        Assert.ThrowsAny<IOException>(() => config.MoveTo(config.In(Path.Combine(_dir, "a file"))));

        Assert.Equal(Usual, config.Path);
        Assert.Equal(["settings.json=S"], In(Start().Path));
    }
}

public sealed class JsonPairedDeviceStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("MouseSarTests").FullName;
    private static readonly Pairing.PairedDevice Phone = new("ab", "手机", DateTimeOffset.UnixEpoch);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Follows_its_file_when_that_is_moved()
    {
        var folder = "first";
        var store = new Pairing.JsonPairedDeviceStore(() => Path.Combine(_dir, folder, "paired-devices.json"));
        store.Save([Phone]);
        Directory.Move(Path.Combine(_dir, "first"), Path.Combine(_dir, "second"));
        folder = "second";

        Assert.Equal([Phone], store.Load());
        store.Save([]);

        Assert.False(Directory.Exists(Path.Combine(_dir, "first")));
    }

    [Fact]
    public void Says_when_the_list_cannot_be_written()
    {
        var file = Path.Combine(_dir, "in the way");
        File.WriteAllText(file, "");
        var store = new Pairing.JsonPairedDeviceStore(Path.Combine(file, "paired-devices.json"));
        Assert.ThrowsAny<IOException>(() => store.Save([Phone]));

        var failures = 0;
        store.SaveFailed += _ => failures++;
        store.Save([Phone]);

        Assert.Equal(1, failures);
    }
}
