using MouseSar.Core.Protocol;

namespace MouseSar.Core.Tests;

/// <summary>Every line of protocol/golden-samples.txt must encode to its bytes and decode back.</summary>
public class ProtocolGoldenSampleTests
{
    public static TheoryData<string, string> Samples()
    {
        var data = new TheoryData<string, string>();
        foreach (var line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "golden-samples.txt")))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var parts = line.Split('|');
            data.Add(parts[0].Trim(), parts[1].Trim());
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Encodes_message_to_golden_bytes(string message, string hex)
    {
        Assert.Equal(hex, ToHex(ProtocolCodec.Encode(ParseMessage(message))));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Decodes_golden_bytes_to_message(string message, string hex)
    {
        Assert.Equal(ParseMessage(message), ProtocolCodec.Decode(Convert.FromHexString(hex.Replace(" ", ""))));
    }

    [Fact]
    public void Reads_consecutive_frames_from_a_stream()
    {
        var bytes = Convert.FromHexString("00050200 03FFFE 00020300".Replace(" ", ""));
        using var stream = new MemoryStream(bytes);

        Assert.Equal(new RelativeMove(3, -2), ProtocolCodec.ReadFrame(stream));
        Assert.Equal(new ButtonDown(MouseButton.Left), ProtocolCodec.ReadFrame(stream));
        Assert.Null(ProtocolCodec.ReadFrame(stream));
    }

    [Fact]
    public void A_type_from_a_newer_version_is_told_apart_from_a_malformed_message()
    {
        Assert.Equal(new UnknownMessage(0xF0), ProtocolCodec.Decode([0x00, 0x03, 0xF0, 0x01, 0x02]));
        Assert.Throws<ProtocolException>(() => ProtocolCodec.Decode([0x00, 0x02, 0x81, 0x00]));
    }

    [Fact]
    public void Rejects_text_that_is_not_valid_utf8()
    {
        Assert.Throws<ProtocolException>(() => ProtocolCodec.Decode([0x00, 0x02, 0x10, 0xFF]));
    }

    private static string ToHex(byte[] bytes) => string.Join(' ', bytes.Select(b => b.ToString("X2")));

    private static Message ParseMessage(string text)
    {
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var fields = tokens.Skip(1).Select(t => t.Split('=')).ToDictionary(kv => kv[0], kv => kv[1]);
        return tokens[0] switch
        {
            "Handshake" => new Handshake(int.Parse(fields["version"])),
            "RelativeMove" => new RelativeMove(int.Parse(fields["dx"]), int.Parse(fields["dy"])),
            "MovedAt" => new MovedAt(uint.Parse(fields["millis"])),
            "ButtonDown" => new ButtonDown(Enum.Parse<MouseButton>(fields["button"])),
            "ButtonUp" => new ButtonUp(Enum.Parse<MouseButton>(fields["button"])),
            "TextInput" => new TextInput(fields["text"]),
            "KeyDown" => new KeyDown(int.Parse(fields["key"])),
            "KeyUp" => new KeyUp(int.Parse(fields["key"])),
            "PopupMessage" => new PopupMessage(
                fields["title"], fields["content"], int.Parse(fields["fontSize"]),
                fields["autoClose"] == "none" ? null : int.Parse(fields["autoClose"]), bool.Parse(fields["fullScreen"])),
            "PopupRejected" => new PopupRejected(),
            "Scroll" => new Scroll(int.Parse(fields["dx"]), int.Parse(fields["dy"])),
            "Zoom" => new Zoom(int.Parse(fields["delta"])),
            "Heartbeat" => new Heartbeat(),
            "DisplayList" => new DisplayList(fields["displays"].Length == 0 ? [] : fields["displays"].Split(';').Select(d =>
            {
                var p = d.Split(':');
                var size = p[1].Split('x');
                return new DisplayInfo(int.Parse(p[0]), p[3], int.Parse(size[0]), int.Parse(size[1]), p[2] == "primary");
            }).ToList()),
            "RequestDisplays" => new RequestDisplays(),
            "StartCast" => new StartCast(int.Parse(fields["displayId"]), int.Parse(fields["maxHeight"]),
                int.Parse(fields["bitrateKbps"]), int.Parse(fields["fps"])),
            "StopCast" => new StopCast(),
            "CastStarted" => new CastStarted(int.Parse(fields["displayId"]), int.Parse(fields["width"]), int.Parse(fields["height"])),
            "VideoHello" => new VideoHello(),
            "CastStopped" => new CastStopped(fields["reason"]),
            "SetCursorMode" => new SetCursorMode(Enum.Parse<CursorMode>(fields["mode"])),
            "CursorAppearance" => new CursorAppearance(Convert.ToInt32(fields["edge"], 16), Convert.ToInt32(fields["glow"], 16),
                int.Parse(fields["glowStrength"]), bool.Parse(fields["showLabel"]), int.Parse(fields.GetValueOrDefault("size", "100"))),
            "TouchFrame" => new TouchFrame(int.Parse(fields["displayId"]), fields["contacts"].Length == 0 ? [] :
                fields["contacts"].Split(';').Select(c =>
                {
                    var p = c.Split(':');
                    return new TouchContact(int.Parse(p[0]), Enum.Parse<TouchPhase>(p[1]), int.Parse(p[2]), int.Parse(p[3]));
                }).ToList()),
            "Disconnected" => new Disconnected(Enum.Parse<DisconnectReason>(fields["reason"])),
            "PairRequest" => new PairRequest(Enum.Parse<PairMethod>(fields["method"]), fields["proof"], fields["deviceName"]),
            "PairResult" => new PairResult(Enum.Parse<PairOutcome>(fields["result"])),
            "Welcome" => new Welcome(bool.Parse(fields["paired"]), fields["pcName"]),
            "SetDeviceName" => new SetDeviceName(fields["name"]),
            "Announce" => new Announce(int.Parse(fields["port"]), fields["fingerprint"], fields["pcName"]),
            "FollowCursor" => new FollowCursor(bool.Parse(fields["on"])),
            "CursorPosition" => new CursorPosition(int.Parse(fields["x"]), int.Parse(fields["y"])),
            "DrawOwnCursor" => new DrawOwnCursor(bool.Parse(fields["on"])),
            "OwnCursor" => new OwnCursor(int.Parse(fields["x"]), int.Parse(fields["y"]), int.Parse(fields["width"]),
                int.Parse(fields["height"]), int.Parse(fields["moves"]), int.Parse(fields["style"])),
            "DrawSystemCursor" => new DrawSystemCursor(bool.Parse(fields["on"])),
            "SystemCursorAt" => new SystemCursorAt(int.Parse(fields["x"]), int.Parse(fields["y"]), int.Parse(fields["width"]),
                int.Parse(fields["height"]), int.Parse(fields["moves"]), int.Parse(fields["shape"])),
            "SystemCursorShape" => new SystemCursorShape(int.Parse(fields["id"]), int.Parse(fields["width"]), int.Parse(fields["height"]),
                int.Parse(fields["hotX"]), int.Parse(fields["hotY"]), int.Parse(fields["percent"]), Convert.FromHexString(fields["packed"])),
            "Ping" => new Ping(int.Parse(fields["id"])),
            "Pong" => new Pong(int.Parse(fields["id"])),
            "CursorLabel" => new CursorLabel(int.Parse(fields["size"]), Convert.ToInt32(fields["fill"], 16)),
            "ClipboardText" => new ClipboardText(fields["text"]),
            "RequestClipboard" => new RequestClipboard(),
            "SetClipboardSync" => new SetClipboardSync(bool.Parse(fields["on"])),
            "FileOffer" => new FileOffer(int.Parse(fields["id"]), long.Parse(fields["size"]), fields["name"]),
            "SendFile" => new SendFile(long.Parse(fields["size"]), fields["name"], fields.GetValueOrDefault("folder", "")),
            "FetchFile" => new FetchFile(int.Parse(fields["id"])),
            "FileAccepted" => new FileAccepted(),
            "FileRefused" => new FileRefused(fields["reason"]),
            "FileDone" => new FileDone(),
            "RequestWindows" => new RequestWindows(),
            "WindowList" => new WindowList(fields["windows"].Length == 0 ? [] : fields["windows"].Split(';').Select(w =>
            {
                var p = w.Split(':');
                var size = p[1].Split('x');
                return new WindowInfo(uint.Parse(p[0]), p[3], p[4], int.Parse(size[0]), int.Parse(size[1]), p[2] == "minimized");
            }).ToList()),
            "StartWindowCast" => new StartWindowCast(uint.Parse(fields["windowId"]), int.Parse(fields["maxHeight"]),
                int.Parse(fields["bitrateKbps"]), int.Parse(fields["fps"])),
            "WindowCastStarted" => new WindowCastStarted(uint.Parse(fields["windowId"]), int.Parse(fields["width"]), int.Parse(fields["height"]), fields["title"]),
            "WindowState" => new WindowState(Enum.Parse<WindowCondition>(fields["state"])),
            "SetWindowInFront" => new SetWindowInFront(bool.Parse(fields["on"])),
            "ListFolder" => new ListFolder(fields["path"]),
            "FolderEntries" => new FolderEntries(bool.Parse(fields["last"]), fields["entries"].Length == 0 ? [] : fields["entries"].Split(';').Select(e =>
            {
                var p = e.Split(',');
                return new PcEntry(Enum.Parse<PcEntryKind>(p[0]), p[3], long.Parse(p[1]), long.Parse(p[2]), p[4]);
            }).ToList()),
            "FetchPath" => new FetchPath(fields["path"]),
            _ => throw new ArgumentException($"Unknown message in golden sample: {text}"),
        };
    }
}
