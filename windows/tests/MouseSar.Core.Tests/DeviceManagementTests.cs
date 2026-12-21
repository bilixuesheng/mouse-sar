using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;
using MouseSar.Core.Settings;

namespace MouseSar.Core.Tests;

public class DeviceManagementTests
{
    private const string PhoneA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string PhoneB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private readonly RecordingDesktopPort _desktop = new();
    private readonly InMemoryPairedDeviceStore _store = new([
        new PairedDevice(PhoneA, "手机 A", DateTimeOffset.UnixEpoch),
        new PairedDevice(PhoneB, "手机 B", DateTimeOffset.UnixEpoch),
    ]);
    private readonly SessionCore _session;
    private readonly List<string> _dropped = [];
    private readonly Dictionary<string, Message> _lastReply = [];

    public DeviceManagementTests() => _session = new SessionCore(_desktop, new SessionOptions { PairedDeviceStore = _store });

    private DeviceConnection Connect(string fingerprint, List<Message>? replies = null)
    {
        var device = _session.Accept(fingerprint, m =>
        {
            replies?.Add(m);
            _lastReply[fingerprint] = m;
        }, () => _dropped.Add(fingerprint));
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        return device;
    }

    [Fact]
    public void Two_devices_drive_the_same_system_cursor_and_the_latest_input_wins()
    {
        var a = Connect(PhoneA);
        var b = Connect(PhoneB);

        a.Receive(new RelativeMove(10, 0));
        b.Receive(new RelativeMove(-3, 4));
        a.Receive(new ButtonDown(MouseButton.Left));
        b.Receive(new RelativeMove(1, 1));
        a.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal<DesktopAction>([
            new CursorMovedBy(10, 0), new CursorMovedBy(-3, 4), new ButtonPressed(MouseButton.Left),
            new CursorMovedBy(1, 1), new ButtonReleased(MouseButton.Left),
        ], _desktop.Actions);
        Assert.Equal(["手机 A", "手机 B"], _session.ConnectedDevices.Select(d => d.Name));
    }

    [Fact]
    public void A_phone_renames_itself_in_the_lists_and_in_the_paired_store()
    {
        var a = Connect(PhoneA);
        var pairedChanges = 0;
        _session.PairedDevicesChanged += () => pairedChanges++;

        a.Receive(new SetDeviceName("  客厅的\n手机 "));

        Assert.Equal(["客厅的手机"], _session.ConnectedDevices.Select(d => d.Name));
        Assert.Equal("客厅的手机", _store.Load().Single(p => p.Fingerprint == PhoneA).Name);
        Assert.Equal(1, pairedChanges);

        // The same name again changes nothing; the next connection already uses the new name.
        a.Receive(new SetDeviceName("客厅的手机"));
        Assert.Equal(1, pairedChanges);
        _session.DisconnectAll();
        Connect(PhoneA);
        Assert.Equal(["客厅的手机"], _session.ConnectedDevices.Select(d => d.Name));
    }

    [Fact]
    public void Disconnecting_one_device_leaves_the_other_connected()
    {
        Connect(PhoneA);
        var b = Connect(PhoneB);

        _session.Disconnect(_session.ConnectedDevices.Single(d => d.Name == "手机 A").Id);
        b.Receive(new RelativeMove(1, 0));

        Assert.Equal([PhoneA], _dropped);
        Assert.Equal(new Disconnected(DisconnectReason.ByUser), _lastReply[PhoneA]);
        Assert.Equal(["手机 B"], _session.ConnectedDevices.Select(d => d.Name));
        Assert.Equal(new CursorMovedBy(1, 0), _desktop.Actions[^1]);
    }

    [Fact]
    public void Disconnect_all_drops_every_device_and_releases_what_they_hold()
    {
        var a = Connect(PhoneA);
        var b = Connect(PhoneB);
        a.Receive(new KeyDown(0x11));
        b.Receive(new ButtonDown(MouseButton.Left));
        _desktop.Actions.Clear();

        _session.DisconnectAll();

        Assert.Equal([PhoneA, PhoneB], _dropped);
        Assert.Equal(0, _session.ConnectedDeviceCount);
        Assert.Equal(new Disconnected(DisconnectReason.All), _lastReply[PhoneA]);
        Assert.Equal(new Disconnected(DisconnectReason.All), _lastReply[PhoneB]);
        Assert.Equal<DesktopAction>([new KeyReleased(0x11), new ButtonReleased(MouseButton.Left)], _desktop.Actions);
    }

    [Fact]
    public void Input_still_in_flight_after_disconnect_all_is_ignored()
    {
        var a = Connect(PhoneA);
        _session.DisconnectAll();

        Assert.Throws<ProtocolException>(() => a.Receive(new RelativeMove(5, 5)));
        a.Close(); // the transport's own cleanup afterwards is harmless
        Assert.Empty(_desktop.Actions);
        Assert.Equal(0, _session.ConnectedDeviceCount);
    }

    [Fact]
    public void Disconnect_all_also_drops_devices_that_are_still_pairing()
    {
        var stranger = _session.Accept(new string('c', 64), drop: () => _dropped.Add("stranger"));
        stranger.Receive(new Handshake(ProtocolCodec.CurrentVersion));

        _session.DisconnectAll();

        Assert.Equal(["stranger"], _dropped);
    }

    [Fact]
    public void A_removed_device_is_dropped_and_refused_when_it_reconnects()
    {
        var a = Connect(PhoneA);
        a.Receive(new KeyDown(0x12));

        _session.RemovePairedDevice(PhoneA);
        Assert.Equal(new Disconnected(DisconnectReason.Removed), _lastReply[PhoneA]);
        var replies = new List<Message>();
        var again = Connect(PhoneA, replies);

        Assert.Equal([PhoneA], _dropped);
        Assert.Equal([PhoneB], _store.Load().Select(d => d.Fingerprint));
        Assert.Equal(new KeyReleased(0x12), _desktop.Actions[^1]);
        Assert.False(((Welcome)replies.Single()).Paired);
        Assert.Throws<ProtocolException>(() => again.Receive(new RelativeMove(1, 1)));
    }

    [Fact]
    public void A_dropped_device_does_not_leave_a_drag_button_held()
    {
        var a = Connect(PhoneA);
        a.Receive(new ButtonDown(MouseButton.Left));

        a.Close();

        Assert.Equal(new ButtonReleased(MouseButton.Left), _desktop.Actions[^1]);
    }

    [Fact]
    public void Heartbeats_are_answered_without_touching_the_desktop()
    {
        var replies = new List<Message>();
        var a = Connect(PhoneA, replies);
        replies.Clear();

        a.Receive(new Heartbeat());

        Assert.Equal([new Heartbeat()], replies);
        Assert.Empty(_desktop.Actions);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Shift+D", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 'D')]
    [InlineData("win + f12", HotkeyModifiers.Win, 0x7B)]
    [InlineData("Ctrl+Alt+Delete", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x2E)]
    [InlineData("Alt+Shift+7", HotkeyModifiers.Alt | HotkeyModifiers.Shift, '7')]
    public void Hotkeys_parse_from_text(string text, HotkeyModifiers modifiers, int key)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(new Hotkey(modifiers, key), hotkey);
    }

    [Theory]
    [InlineData("D")]
    [InlineData("Shift+D")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+D+E")]
    [InlineData("Ctrl+Banana")]
    [InlineData("")]
    public void Invalid_hotkeys_are_refused(string text)
    {
        Assert.False(Hotkey.TryParse(text, out _));
    }

    [Fact]
    public void Hotkeys_print_back_in_canonical_order()
    {
        Assert.Equal("Ctrl+Alt+Shift+D", Hotkey.DisconnectAllDefault.ToString());
        Assert.Equal("Ctrl+Win+F5", new Hotkey(HotkeyModifiers.Win | HotkeyModifiers.Ctrl, 0x74).ToString());
        Assert.Null(Hotkey.FromKeyPress(HotkeyModifiers.Ctrl, 0x11));
        Assert.Equal("Alt+PageUp", Hotkey.FromKeyPress(HotkeyModifiers.Alt, 0x21)?.ToString());
    }

    [Fact]
    public void Settings_fall_back_to_the_default_hotkey_when_the_stored_one_is_broken()
    {
        Assert.Equal(Hotkey.DisconnectAllDefault, new PcSettings().DisconnectHotkey());
        Assert.Equal(Hotkey.DisconnectAllDefault, new PcSettings { DisconnectAllHotkey = "Shift+X" }.DisconnectHotkey());
        Assert.Equal("Ctrl+F9", new PcSettings { DisconnectAllHotkey = "Ctrl+F9" }.DisconnectHotkey().ToString());
    }
}
