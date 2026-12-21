using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

public class SessionCoreTests
{
    private const string PhoneFingerprint = "1111111111111111111111111111111111111111111111111111111111111111";
    private readonly RecordingDesktopPort _desktop = new();
    private readonly SessionCore _session;

    public SessionCoreTests() => _session = new SessionCore(_desktop, new SessionOptions
    {
        PairedDeviceStore = new InMemoryPairedDeviceStore([new PairedDevice(PhoneFingerprint, "小米 14", DateTimeOffset.UnixEpoch)]),
    });

    private DeviceConnection ConnectedDevice(Action<Message>? send = null)
    {
        var device = _session.Accept(PhoneFingerprint, send);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        return device;
    }

    [Fact]
    public void Relative_move_moves_the_system_cursor()
    {
        var device = ConnectedDevice();

        device.Receive(new RelativeMove(3, -2));

        Assert.Equal([new CursorMovedBy(3, -2)], _desktop.Actions);
    }

    [Fact]
    public void Button_down_and_up_press_and_release_the_system_button()
    {
        var device = ConnectedDevice();

        device.Receive(new ButtonDown(MouseButton.Left));
        device.Receive(new ButtonUp(MouseButton.Left));

        Assert.Equal([new ButtonPressed(MouseButton.Left), new ButtonReleased(MouseButton.Left)], _desktop.Actions);
    }

    [Fact]
    public void Scroll_scrolls_the_system_wheel_both_ways()
    {
        var device = ConnectedDevice();

        device.Receive(new Scroll(0, -120));
        device.Receive(new Scroll(30, 0));

        Assert.Equal([new WheelScrolled(0, -120), new WheelScrolled(30, 0)], _desktop.Actions);
    }

    [Fact]
    public void Zoom_is_a_ctrl_wheel()
    {
        var device = ConnectedDevice();

        device.Receive(new Zoom(120));

        Assert.Equal([new CtrlWheelScrolled(120)], _desktop.Actions);
    }

    [Fact]
    public void Text_input_types_unicode_text_without_the_pc_input_method()
    {
        var device = ConnectedDevice();

        device.Receive(new TextInput("你好，Mouse SAR 😀"));

        Assert.Equal([new TextTyped("你好，Mouse SAR 😀")], _desktop.Actions);
    }

    [Fact]
    public void Modifier_combo_presses_keys_in_order_and_releases_in_reverse()
    {
        const int ctrl = 0x11, shift = 0x10, esc = 0x1B;
        var device = ConnectedDevice();

        device.Receive(new KeyDown(ctrl));
        device.Receive(new KeyDown(shift));
        device.Receive(new KeyDown(esc));
        device.Receive(new KeyUp(esc));
        device.Receive(new KeyUp(shift));
        device.Receive(new KeyUp(ctrl));

        Assert.Equal(
            [
                new KeyPressed(ctrl), new KeyPressed(shift), new KeyPressed(esc),
                new KeyReleased(esc), new KeyReleased(shift), new KeyReleased(ctrl),
            ],
            _desktop.Actions);
    }

    [Fact]
    public void Keys_still_held_when_a_device_disconnects_are_released()
    {
        const int ctrl = 0x11, alt = 0x12, a = 0x41;
        var device = ConnectedDevice();
        device.Receive(new KeyDown(ctrl));
        device.Receive(new KeyDown(alt));
        device.Receive(new KeyDown(a));
        device.Receive(new KeyUp(a));
        _desktop.Actions.Clear();

        device.Close();

        Assert.Equal([new KeyReleased(alt), new KeyReleased(ctrl)], _desktop.Actions);
    }

    [Fact]
    public void Device_counts_as_connected_from_handshake_until_closed()
    {
        var device = _session.Accept(PhoneFingerprint);
        Assert.Equal(0, _session.ConnectedDeviceCount);

        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        Assert.Equal(1, _session.ConnectedDeviceCount);

        device.Close();
        Assert.Equal(0, _session.ConnectedDeviceCount);
    }

    [Fact]
    public void Input_before_handshake_is_rejected_without_touching_the_desktop()
    {
        var device = _session.Accept(PhoneFingerprint);

        Assert.Throws<ProtocolException>(() => device.Receive(new RelativeMove(1, 1)));
        Assert.Empty(_desktop.Actions);
    }

    [Fact]
    public void Handshake_with_unsupported_version_is_rejected()
    {
        var device = _session.Accept(PhoneFingerprint);

        Assert.Throws<ProtocolException>(() => device.Receive(new Handshake(ProtocolCodec.CurrentVersion + 1)));
        Assert.Equal(0, _session.ConnectedDeviceCount);
    }

    [Fact]
    public void Popup_message_is_shown_with_its_parameters_and_the_sending_device_name()
    {
        var device = ConnectedDevice();
        var popup = new PopupMessage("提醒", "该开会了", 48, 10, FullScreen: true);

        device.Receive(popup);

        Assert.Equal([new PopupShown("小米 14", popup)], _desktop.Actions);
    }

    [Fact]
    public void Popup_is_rejected_back_to_the_device_when_receiving_popups_is_turned_off()
    {
        var replies = new List<Message>();
        var device = ConnectedDevice(replies.Add);
        replies.Clear();
        _session.PopupsEnabled = false;

        device.Receive(new PopupMessage("提醒", "该开会了", 24, null, FullScreen: false));

        Assert.Empty(_desktop.Actions);
        Assert.Equal([new PopupRejected()], replies);
    }
}
