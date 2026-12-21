using MouseSar.Core.Pairing;
using MouseSar.Core.Protocol;
using MouseSar.Core.Session;

namespace MouseSar.Core.Tests;

public class PairingTests
{
    private const string Phone = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string OtherPhone = "2222222222222222222222222222222222222222222222222222222222222222";
    private const string Pc = "3333333333333333333333333333333333333333333333333333333333333333";

    private readonly RecordingDesktopPort _desktop = new();
    private readonly InMemoryPairedDeviceStore _store = new();
    private readonly SessionCore _session;
    private readonly List<Message> _replies = [];
    private byte _nextRandom = 1;

    public PairingTests() => _session = new SessionCore(_desktop, new SessionOptions
    {
        PcName = "书房电脑",
        ServerFingerprint = Pc,
        PairedDeviceStore = _store,
        RandomBytes = n => Enumerable.Repeat(_nextRandom++, n).ToArray(),
        Time = new FixedTime(new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero)),
    });

    private DeviceConnection Handshaken(string? fingerprint = Phone)
    {
        var device = _session.Accept(fingerprint, _replies.Add);
        device.Receive(new Handshake(ProtocolCodec.CurrentVersion));
        return device;
    }

    private string QrProof(string phone = Phone, string pc = Pc) =>
        PairingCrypto.Proof(Convert.FromHexString(_session.CurrentPairingCode.Token), phone, pc);

    private string PinProof(string? pin = null, string phone = Phone) =>
        PairingCrypto.Proof(PairingCrypto.PinSecret(pin ?? _session.CurrentPairingCode.Pin), phone, Pc);

    [Fact]
    public void An_unpaired_device_is_welcomed_as_unpaired_and_cannot_send_any_input()
    {
        var device = Handshaken();

        Assert.Equal([new Welcome(false, "书房电脑")], _replies);
        Assert.Throws<ProtocolException>(() => device.Receive(new RelativeMove(5, 5)));
        Assert.Throws<ProtocolException>(() => Handshaken().Receive(new KeyDown(0x5B)));
        Assert.Throws<ProtocolException>(() => Handshaken().Receive(new PopupMessage("t", "c", 20, null, false)));
        Assert.Empty(_desktop.Actions);
        Assert.Equal(0, _session.ConnectedDeviceCount);
    }

    [Fact]
    public void Scanning_the_qr_code_pairs_at_once_and_the_device_can_then_control_the_pc()
    {
        var device = Handshaken();

        device.Receive(new PairRequest(PairMethod.QrCode, QrProof(), "Pixel 8"));
        device.Receive(new RelativeMove(1, 2));

        Assert.Equal([new Welcome(false, "书房电脑"), new PairResult(PairOutcome.Accepted)], _replies);
        Assert.Equal([new CursorMovedBy(1, 2)], _desktop.Actions);
        Assert.Equal(1, _session.ConnectedDeviceCount);
        Assert.Equal([new PairedDevice(Phone, "Pixel 8", new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero))], _store.Load());
    }

    [Fact]
    public void A_correct_pin_asks_the_user_and_pairs_when_allowed()
    {
        var device = Handshaken();

        device.Receive(new PairRequest(PairMethod.Pin, PinProof(), "Pixel 8"));
        Assert.Equal([new AskedToPair("Pixel 8")], _desktop.Actions);
        Assert.Equal(0, _session.ConnectedDeviceCount);
        _desktop.PairingPrompts.Single()(true);
        device.Receive(new ButtonDown(MouseButton.Left));

        Assert.Equal(new PairResult(PairOutcome.Accepted), _replies[^1]);
        Assert.Equal(new ButtonPressed(MouseButton.Left), _desktop.Actions[^1]);
        Assert.Equal("Pixel 8", _session.PairedDevices.Single().Name);
    }

    [Fact]
    public void Pairing_fails_when_the_user_rejects_it()
    {
        var device = Handshaken();
        device.Receive(new PairRequest(PairMethod.Pin, PinProof(), "Pixel 8"));

        _desktop.PairingPrompts.Single()(false);

        Assert.Equal(new PairResult(PairOutcome.Rejected), _replies[^1]);
        Assert.Throws<ProtocolException>(() => device.Receive(new RelativeMove(1, 1)));
        Assert.Empty(_session.PairedDevices);
    }

    [Fact]
    public void A_wrong_pin_fails_without_asking_the_user()
    {
        var device = Handshaken();
        var wrongPin = _session.CurrentPairingCode.Pin == "000000" ? "000001" : "000000";

        device.Receive(new PairRequest(PairMethod.Pin, PinProof(wrongPin), "Pixel 8"));

        Assert.Equal(new PairResult(PairOutcome.WrongCode), _replies[^1]);
        Assert.Empty(_desktop.Actions);
        Assert.Throws<ProtocolException>(() => device.Receive(new RelativeMove(1, 1)));
    }

    [Fact]
    public void Repeated_wrong_codes_replace_the_pin_so_it_cannot_be_guessed()
    {
        var device = Handshaken();
        var before = _session.CurrentPairingCode;
        var changes = 0;
        _session.PairingCodeChanged += () => changes++;

        for (var i = 0; i < SessionCore.MaxWrongCodes; i++)
            device.Receive(new PairRequest(PairMethod.Pin, new string('0', 64), "Pixel 8"));

        Assert.NotEqual(before, _session.CurrentPairingCode);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void A_proof_made_for_another_pc_certificate_is_rejected()
    {
        var device = Handshaken();
        var mitmCertificate = "4444444444444444444444444444444444444444444444444444444444444444";

        device.Receive(new PairRequest(PairMethod.QrCode, QrProof(pc: mitmCertificate), "Pixel 8"));

        Assert.Equal(new PairResult(PairOutcome.WrongCode), _replies[^1]);
        Assert.Empty(_session.PairedDevices);
    }

    [Fact]
    public void A_qr_code_works_only_once()
    {
        var proofForOtherPhone = QrProof(phone: OtherPhone);
        Handshaken().Receive(new PairRequest(PairMethod.QrCode, QrProof(), "Pixel 8"));

        Handshaken(OtherPhone).Receive(new PairRequest(PairMethod.QrCode, proofForOtherPhone, "陌生人"));

        Assert.Equal(new PairResult(PairOutcome.WrongCode), _replies[^1]);
        Assert.Equal(["Pixel 8"], _session.PairedDevices.Select(d => d.Name));
    }

    [Fact]
    public void A_device_without_a_client_certificate_cannot_pair()
    {
        var device = Handshaken(fingerprint: null);

        device.Receive(new PairRequest(PairMethod.QrCode, new string('0', 64), "Pixel 8"));

        Assert.Equal(new PairResult(PairOutcome.Rejected), _replies[^1]);
        Assert.Empty(_session.PairedDevices);
    }

    [Fact]
    public void A_paired_device_reconnects_without_asking_again()
    {
        Handshaken().Receive(new PairRequest(PairMethod.QrCode, QrProof(), "Pixel 8"));
        _replies.Clear();

        var again = Handshaken();
        again.Receive(new PopupMessage("提醒", "到了", 20, null, false));

        Assert.Equal([new Welcome(true, "书房电脑")], _replies);
        Assert.Equal(new PopupShown("Pixel 8", new PopupMessage("提醒", "到了", 20, null, false)), _desktop.Actions.Single());
    }

    [Fact]
    public void Pairing_survives_a_restart_through_the_store()
    {
        Handshaken().Receive(new PairRequest(PairMethod.QrCode, QrProof(), "Pixel 8"));

        var restarted = new SessionCore(_desktop, new SessionOptions { ServerFingerprint = Pc, PairedDeviceStore = _store });
        var replies = new List<Message>();
        restarted.Accept(Phone, replies.Add).Receive(new Handshake(ProtocolCodec.CurrentVersion));

        Assert.True(((Welcome)replies.Single()).Paired);
    }

    [Fact]
    public void An_answer_that_arrives_after_the_device_left_is_ignored()
    {
        var device = Handshaken();
        device.Receive(new PairRequest(PairMethod.Pin, PinProof(), "Pixel 8"));
        device.Close();

        _desktop.PairingPrompts.Single()(true);

        Assert.Empty(_session.PairedDevices);
        Assert.Equal(0, _session.ConnectedDeviceCount);
    }

    [Fact]
    public void Every_pairing_replaces_the_pin_and_token()
    {
        var before = _session.CurrentPairingCode;

        Handshaken().Receive(new PairRequest(PairMethod.QrCode, QrProof(), "Pixel 8"));

        Assert.NotEqual(before.Pin, _session.CurrentPairingCode.Pin);
        Assert.NotEqual(before.Token, _session.CurrentPairingCode.Token);
        Assert.Matches("^[0-9]{6}$", _session.CurrentPairingCode.Pin);
        Assert.Matches("^[0-9a-f]{32}$", _session.CurrentPairingCode.Token);
    }

    [Fact]
    public void Device_names_are_trimmed_and_never_empty()
    {
        Handshaken().Receive(new PairRequest(PairMethod.QrCode, QrProof(), "  \n "));

        Assert.Equal("手机端", _session.PairedDevices.Single().Name);
    }

    [Fact]
    public void Json_store_round_trips_and_treats_a_broken_file_as_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), $"msar-paired-{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonPairedDeviceStore(path);
            var devices = new[] { new PairedDevice(Phone, "Pixel 8", DateTimeOffset.UnixEpoch) };
            store.Save(devices);
            Assert.Equal(devices, new JsonPairedDeviceStore(path).Load());

            File.WriteAllText(path, "{ not json");
            Assert.Empty(new JsonPairedDeviceStore(path).Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

/// <summary>Every line of protocol/pairing-samples.txt.</summary>
public class PairingSampleTests
{
    public static TheoryData<string, string> Samples(string kind)
    {
        var data = new TheoryData<string, string>();
        foreach (var line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "pairing-samples.txt")))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || !line.StartsWith(kind + " ")) continue;
            var parts = line.Split('|');
            data.Add(parts[0].Trim(), parts[1].Trim());
        }
        return data;
    }

    private static Dictionary<string, string> Fields(string sample) =>
        sample.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(t => t.Split('=', 2)).ToDictionary(kv => kv[0], kv => kv[1].Replace("%20", " "));

    [Theory]
    [MemberData(nameof(Samples), "PairingProof")]
    public void Proof_matches_the_sample(string sample, string expected)
    {
        var f = Fields(sample);
        var (kind, value) = (f["secret"].Split(':')[0], f["secret"].Split(':')[1]);
        var secret = kind == "pin" ? PairingCrypto.PinSecret(value) : Convert.FromHexString(value);

        Assert.Equal(expected, PairingCrypto.Proof(secret, f["client"], f["server"]));
    }

    [Theory]
    [MemberData(nameof(Samples), "PairingUri")]
    public void Qr_uri_matches_the_sample(string sample, string expected)
    {
        var f = Fields(sample);

        Assert.Equal(expected, PairingUri.Format(f["pcName"], f["hosts"].Split(','), int.Parse(f["port"]), f["fingerprint"], f["token"]));
    }

    [Fact]
    public void Fingerprint_is_lowercase_sha256_hex()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", PairingCrypto.Fingerprint("abc"u8));
    }
}
