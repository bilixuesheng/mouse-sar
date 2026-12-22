using MouseSar.Core.Settings;

namespace MouseSar.Core.Tests;

public sealed class PcSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "MouseSarTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void First_run_listens_on_the_default_port()
    {
        Assert.Equal(47800, PcSettings.Load(SettingsPath).Port);
    }

    [Fact]
    public void A_saved_port_is_used_on_the_next_start()
    {
        PcSettings.Load(SettingsPath).WithPort(50123).Save(SettingsPath);

        Assert.Equal(50123, PcSettings.Load(SettingsPath).Port);
    }

    [Fact]
    public void Receiving_popups_is_on_by_default_and_turning_it_off_is_remembered()
    {
        Assert.True(PcSettings.Load(SettingsPath).ReceivePopups);

        (PcSettings.Load(SettingsPath) with { ReceivePopups = false }).Save(SettingsPath);

        Assert.False(PcSettings.Load(SettingsPath).ReceivePopups);
    }

    [Fact]
    public void Shows_its_window_when_started_unless_the_user_wants_only_the_tray()
    {
        Assert.False(PcSettings.Load(SettingsPath).StartInTray);

        (PcSettings.Load(SettingsPath) with { StartInTray = true }).Save(SettingsPath);

        Assert.True(PcSettings.Load(SettingsPath).StartInTray);
    }

    [Fact]
    public void Received_files_go_to_the_usual_folder_until_another_is_chosen()
    {
        var (usual, chosen) = (Path.Combine(_dir, "usual"), Path.Combine(_dir, "chosen"));
        Assert.Equal(usual, PcSettings.Load(SettingsPath).ReceiveFolderOr(usual));

        (PcSettings.Load(SettingsPath) with { ReceiveFolder = chosen }).Save(SettingsPath);

        Assert.Equal(chosen, PcSettings.Load(SettingsPath).ReceiveFolderOr(usual));
        Assert.Equal(usual, new PcSettings { ReceiveFolder = "not a full path" }.ReceiveFolderOr(usual));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Ports_outside_the_tcp_range_are_rejected(int port)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PcSettings.Load(SettingsPath).WithPort(port));
    }

    [Theory]
    [InlineData("not json {")]
    [InlineData("{\"Port\": 70000}")]
    public void A_broken_settings_file_falls_back_to_defaults(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, content);

        Assert.Equal(47800, PcSettings.Load(SettingsPath).Port);
    }

    [Fact]
    public void Update_mirrors_default_to_the_built_in_list_until_the_user_sets_their_own()
    {
        Assert.Null(PcSettings.Load(SettingsPath).UpdateMirrors);

        (PcSettings.Load(SettingsPath) with { UpdateMirrors = ["https://my.mirror/"] }).Save(SettingsPath);

        Assert.Equal(["https://my.mirror/"], PcSettings.Load(SettingsPath).UpdateMirrors);
    }
}
