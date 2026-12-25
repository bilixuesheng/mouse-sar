using System.Buffers.Binary;
using System.Text;

namespace MouseSar.Core.Protocol;

/// <summary>
/// Encodes and decodes protocol frames: u16 length (big-endian, excluding itself) | u8 type | payload.
/// The byte-level source of truth is protocol/golden-samples.txt.
/// </summary>
public static class ProtocolCodec
{
    public const int CurrentVersion = 0;
    public const int DefaultPort = 47800;

    private const byte TypeHandshake = 0x01;
    private const byte TypeRelativeMove = 0x02;
    private const byte TypeMovedAt = 0x08;
    private const byte TypeButtonDown = 0x03;
    private const byte TypeButtonUp = 0x04;
    private const byte TypeTextInput = 0x10;
    private const byte TypeKeyDown = 0x11;
    private const byte TypeKeyUp = 0x12;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private const byte TypePopupMessage = 0x50;
    private const byte TypePopupRejected = 0x51;
    private const byte PopupFlagFullScreen = 0x01;
    private const byte TypeScroll = 0x05;
    private const byte TypeZoom = 0x06;
    private const byte TypeHeartbeat = 0x07;
    private const byte TypePairRequest = 0x20;
    private const byte TypePairResult = 0x21;
    private const byte TypeWelcome = 0x22;
    private const byte TypeSetDeviceName = 0x24;
    private const byte TypeDisconnected = 0x23;
    private const byte TypeAnnounce = 0x30;
    private const byte TypeDisplayList = 0x40;
    private const byte TypeRequestDisplays = 0x41;
    private const byte TypeStartCast = 0x42;
    private const byte TypeStopCast = 0x43;
    private const byte TypeCastStarted = 0x44;
    private const byte TypeVideoHello = 0x45;
    private const byte TypeCastStopped = 0x46;
    private const byte TypeTouchFrame = 0x60;
    private const byte TypeSetCursorMode = 0x70;
    private const byte TypeCursorAppearance = 0x71;
    private const byte TypeFollowCursor = 0x72;
    private const byte TypeCursorPosition = 0x73;
    private const byte TypeDrawOwnCursor = 0x74;
    private const byte TypeOwnCursor = 0x75;
    private const byte TypePing = 0x76;
    private const byte TypePong = 0x77;
    private const byte TypeCursorLabel = 0x78;
    private const byte TypeDrawSystemCursor = 0x79;
    private const byte TypeSystemCursorAt = 0x7A;
    private const byte TypeSystemCursorShape = 0x7B;
    private const byte TypeClipboardText = 0x80;
    private const byte TypeRequestClipboard = 0x81;
    private const byte TypeSetClipboardSync = 0x82;
    private const byte TypeFileOffer = 0x83;
    private const byte TypeSendFile = 0x84;
    private const byte TypeFetchFile = 0x85;
    private const byte TypeFileAccepted = 0x86;
    private const byte TypeFileRefused = 0x87;
    private const byte TypeFileDone = 0x88;
    private const byte TypeRequestWindows = 0x90;
    private const byte TypeWindowList = 0x91;
    private const byte TypeStartWindowCast = 0x92;
    private const byte TypeWindowCastStarted = 0x93;
    private const byte TypeWindowState = 0x94;
    private const byte TypeSetWindowInFront = 0x95;
    private const byte TypeListFolder = 0xA0;
    private const byte TypeFolderEntries = 0xA1;
    private const byte TypeFetchPath = 0xA2;

    /// <summary>Every type above: one of these that does not decode is malformed, any other is from a newer version.</summary>
    private static readonly HashSet<byte> KnownTypes =
    [
        TypeHandshake, TypeRelativeMove, TypeMovedAt, TypeButtonDown, TypeButtonUp, TypeTextInput, TypeKeyDown, TypeKeyUp, TypePopupMessage,
        TypePopupRejected, TypeScroll, TypeZoom, TypeHeartbeat, TypePairRequest, TypePairResult, TypeWelcome, TypeSetDeviceName,
        TypeDisconnected, TypeAnnounce, TypeDisplayList, TypeRequestDisplays, TypeStartCast, TypeStopCast, TypeCastStarted,
        TypeVideoHello, TypeCastStopped, TypeTouchFrame, TypeSetCursorMode, TypeCursorAppearance, TypeFollowCursor,
        TypeCursorPosition, TypeDrawOwnCursor, TypeOwnCursor, TypePing, TypePong, TypeCursorLabel, TypeDrawSystemCursor,
        TypeSystemCursorAt, TypeSystemCursorShape, TypeClipboardText,
        TypeRequestClipboard, TypeSetClipboardSync, TypeFileOffer, TypeSendFile, TypeFetchFile, TypeFileAccepted, TypeFileRefused,
        TypeFileDone, TypeRequestWindows, TypeWindowList, TypeStartWindowCast, TypeWindowCastStarted, TypeWindowState,
        TypeSetWindowInFront, TypeListFolder, TypeFolderEntries, TypeFetchPath,
    ];
    private const int MaxTouchContacts = 10;
    private const byte WelcomeFlagPaired = 0x01;
    private const int HashLength = 32;

    /// <summary>UDP port the 电脑端 sends <see cref="Announce"/> datagrams to.</summary>
    public const int DiscoveryPort = 47801;
    private static readonly byte[] Magic = "MSAR"u8.ToArray();

    public static byte[] Encode(Message message)
    {
        byte[] body = message switch
        {
            Handshake h => [TypeHandshake, .. Magic, checked((byte)h.Version)],
            RelativeMove m => [TypeRelativeMove, .. Int16(m.Dx), .. Int16(m.Dy)],
            MovedAt m => [TypeMovedAt, .. UInt32(m.Millis)],
            ButtonDown d => [TypeButtonDown, (byte)d.Button],
            ButtonUp u => [TypeButtonUp, (byte)u.Button],
            TextInput t => [TypeTextInput, .. StrictUtf8.GetBytes(t.Text)],
            KeyDown k => [TypeKeyDown, checked((byte)k.Key)],
            KeyUp k => [TypeKeyUp, checked((byte)k.Key)],
            PopupMessage p => [
                TypePopupMessage, p.FullScreen ? PopupFlagFullScreen : (byte)0,
                .. UInt16(p.FontSize), .. UInt16(p.AutoCloseSeconds ?? 0),
                .. Utf8WithLength(p.Title), .. Utf8WithLength(p.Content)],
            PopupRejected => [TypePopupRejected],
            Scroll s => [TypeScroll, .. Int16(s.Dx), .. Int16(s.Dy)],
            Zoom z => [TypeZoom, .. Int16(z.Delta)],
            Heartbeat => [TypeHeartbeat],
            PairRequest r => [TypePairRequest, (byte)r.Method, .. Hash(r.Proof), .. Utf8WithLength(r.DeviceName)],
            PairResult r => [TypePairResult, (byte)r.Result],
            Welcome w => [TypeWelcome, w.Paired ? WelcomeFlagPaired : (byte)0, .. Utf8WithLength(w.PcName)],
            SetDeviceName n => [TypeSetDeviceName, .. StrictUtf8.GetBytes(n.Name)],
            Disconnected d => [TypeDisconnected, (byte)d.Reason],
            DisplayList l => [TypeDisplayList, checked((byte)l.Displays.Count), .. l.Displays.SelectMany(EncodeDisplay)],
            RequestDisplays => [TypeRequestDisplays],
            StartCast c => [TypeStartCast, checked((byte)c.DisplayId), .. UInt16(c.MaxHeight), .. UInt16(c.BitrateKbps), checked((byte)c.Fps)],
            StopCast => [TypeStopCast],
            CastStarted c => [TypeCastStarted, checked((byte)c.DisplayId), .. UInt16(c.Width), .. UInt16(c.Height)],
            VideoHello => [TypeVideoHello],
            CastStopped c => [TypeCastStopped, .. StrictUtf8.GetBytes(c.Reason)],
            SetCursorMode m => [TypeSetCursorMode, (byte)m.Mode],
            CursorAppearance a => [TypeCursorAppearance, .. Rgb(a.EdgeRgb), .. Rgb(a.GlowRgb),
                checked((byte)Math.Clamp(a.GlowStrength, 0, 100)), a.ShowLabel ? (byte)1 : (byte)0,
                .. a.SizePercent == 100 ? (byte[])[] : [(byte)Math.Clamp(a.SizePercent, CursorAppearance.MinSizePercent, CursorAppearance.MaxSizePercent)]],
            TouchFrame t => [TypeTouchFrame, checked((byte)t.DisplayId), checked((byte)t.Contacts.Count),
                .. t.Contacts.SelectMany(c => (byte[])[checked((byte)c.Id), (byte)c.Phase, .. UInt16(c.X), .. UInt16(c.Y)])],
            FollowCursor f => [TypeFollowCursor, f.On ? (byte)1 : (byte)0],
            CursorPosition p => [TypeCursorPosition, .. UInt16(p.X), .. UInt16(p.Y)],
            DrawOwnCursor d => [TypeDrawOwnCursor, d.On ? (byte)1 : (byte)0],
            DrawSystemCursor d => [TypeDrawSystemCursor, d.On ? (byte)1 : (byte)0],
            SystemCursorAt c => [TypeSystemCursorAt, .. UInt16(c.X), .. UInt16(c.Y), .. UInt16(c.Width), .. UInt16(c.Height), .. UInt16(c.Moves), .. UInt16(c.Shape)],
            SystemCursorShape c => [TypeSystemCursorShape, .. UInt16(c.Id), .. UInt16(c.Width), .. UInt16(c.Height), .. UInt16(c.HotX), .. UInt16(c.HotY),
                .. UInt16(c.Percent), .. c.Packed],
            OwnCursor c => [TypeOwnCursor, .. UInt16(c.X), .. UInt16(c.Y), .. UInt16(c.Width), .. UInt16(c.Height), .. UInt16(c.Moves), checked((byte)c.Style)],
            Ping p => [TypePing, checked((byte)p.Id)],
            Pong p => [TypePong, checked((byte)p.Id)],
            CursorLabel l => [TypeCursorLabel, .. UInt16(Math.Clamp(l.SizePercent, CursorLabel.MinSizePercent, CursorLabel.MaxSizePercent)), .. Rgb(l.FillRgb)],
            ClipboardText c => [TypeClipboardText, .. StrictUtf8.GetBytes(c.Text)],
            RequestClipboard => [TypeRequestClipboard],
            SetClipboardSync s => [TypeSetClipboardSync, s.On ? (byte)1 : (byte)0],
            FileOffer f => [TypeFileOffer, .. Int32(f.Id), .. Int64(f.Size), .. Utf8WithLength(f.Name)],
            SendFile f => [TypeSendFile, .. Int64(f.Size), .. Utf8WithLength(f.Name), .. f.Folder.Length == 0 ? (byte[])[] : Utf8WithLength(f.Folder)],
            FetchFile f => [TypeFetchFile, .. Int32(f.Id)],
            FileAccepted => [TypeFileAccepted],
            FileRefused f => [TypeFileRefused, .. StrictUtf8.GetBytes(f.Reason)],
            FileDone => [TypeFileDone],
            RequestWindows => [TypeRequestWindows],
            WindowList l => [TypeWindowList, checked((byte)l.Windows.Count), .. l.Windows.SelectMany(w => (byte[])[
                .. UInt32(w.Id), .. UInt16(w.Width), .. UInt16(w.Height), w.Minimized ? (byte)1 : (byte)0,
                .. Utf8WithLength(w.Title), .. Utf8WithLength(w.Program)])],
            StartWindowCast c => [TypeStartWindowCast, .. UInt32(c.WindowId), .. UInt16(c.MaxHeight), .. UInt16(c.BitrateKbps), checked((byte)c.Fps)],
            WindowCastStarted c => [TypeWindowCastStarted, .. UInt32(c.WindowId), .. UInt16(c.Width), .. UInt16(c.Height), .. Utf8WithLength(c.Title)],
            WindowState s => [TypeWindowState, (byte)s.State],
            SetWindowInFront f => [TypeSetWindowInFront, f.On ? (byte)1 : (byte)0],
            ListFolder l => [TypeListFolder, .. StrictUtf8.GetBytes(l.Path)],
            FolderEntries f => [TypeFolderEntries, f.Last ? (byte)1 : (byte)0, .. UInt16(f.Entries.Count), .. f.Entries.SelectMany(EncodeEntry)],
            FetchPath f => [TypeFetchPath, .. StrictUtf8.GetBytes(f.Path)],
            Announce a => [TypeAnnounce, .. UInt16(a.Port), .. Hash(a.Fingerprint), .. Utf8WithLength(a.PcName)],
            _ => throw new ArgumentException($"Unsupported message {message}"),
        };
        if (body.Length > ushort.MaxValue) throw new ArgumentException("Message too large for one frame");
        var frame = new byte[body.Length + 2];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)body.Length);
        body.CopyTo(frame, 2);
        return frame;
    }

    /// <summary>Decodes one complete frame, including its length prefix.</summary>
    public static Message Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3 || BinaryPrimitives.ReadUInt16BigEndian(frame) != frame.Length - 2)
            throw new ProtocolException("Frame length does not match its prefix");
        return DecodeBody(frame[2..]);
    }

    /// <summary>Reads the next frame from a stream; returns null when the stream ends cleanly between frames.</summary>
    public static Message? ReadFrame(Stream stream)
    {
        Span<byte> prefix = stackalloc byte[2];
        var first = stream.ReadAtLeast(prefix, 2, throwOnEndOfStream: false);
        if (first == 0) return null;
        if (first < 2) throw new ProtocolException("Stream ended inside a frame");
        var body = new byte[BinaryPrimitives.ReadUInt16BigEndian(prefix)];
        stream.ReadExactly(body);
        return DecodeBody(body);
    }

    private static Message DecodeBody(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty) throw new ProtocolException("Empty frame");
        var payload = body[1..];
        return body[0] switch
        {
            TypeHandshake when payload.Length == 5 && payload[..4].SequenceEqual(Magic) => new Handshake(payload[4]),
            TypeRelativeMove when payload.Length == 4 => new RelativeMove(
                BinaryPrimitives.ReadInt16BigEndian(payload), BinaryPrimitives.ReadInt16BigEndian(payload[2..])),
            TypeMovedAt when payload.Length == 4 => new MovedAt(BinaryPrimitives.ReadUInt32BigEndian(payload)),
            TypeButtonDown when payload.Length == 1 => new ButtonDown(Button(payload[0])),
            TypeButtonUp when payload.Length == 1 => new ButtonUp(Button(payload[0])),
            TypeTextInput => new TextInput(Utf8(payload)),
            TypeKeyDown when payload.Length == 1 => new KeyDown(payload[0]),
            TypeKeyUp when payload.Length == 1 => new KeyUp(payload[0]),
            TypePopupMessage => DecodePopup(payload),
            TypePopupRejected when payload.IsEmpty => new PopupRejected(),
            TypeScroll when payload.Length == 4 => new Scroll(
                BinaryPrimitives.ReadInt16BigEndian(payload), BinaryPrimitives.ReadInt16BigEndian(payload[2..])),
            TypeZoom when payload.Length == 2 => new Zoom(BinaryPrimitives.ReadInt16BigEndian(payload)),
            TypeHeartbeat when payload.IsEmpty => new Heartbeat(),
            TypePairRequest => DecodePairRequest(payload),
            TypePairResult when payload.Length == 1 && Enum.IsDefined((PairOutcome)payload[0]) =>
                new PairResult((PairOutcome)payload[0]),
            TypeWelcome => DecodeWelcome(payload),
            TypeSetDeviceName => new SetDeviceName(Utf8(payload)),
            TypeDisconnected when payload.Length == 1 && Enum.IsDefined((DisconnectReason)payload[0]) =>
                new Disconnected((DisconnectReason)payload[0]),
            TypeAnnounce => DecodeAnnounce(payload),
            TypeDisplayList => DecodeDisplayList(payload),
            TypeRequestDisplays when payload.IsEmpty => new RequestDisplays(),
            TypeStartCast when payload.Length == 6 => new StartCast(
                payload[0], BinaryPrimitives.ReadUInt16BigEndian(payload[1..]), BinaryPrimitives.ReadUInt16BigEndian(payload[3..]), payload[5]),
            TypeStopCast when payload.IsEmpty => new StopCast(),
            TypeCastStarted when payload.Length == 5 => new CastStarted(
                payload[0], BinaryPrimitives.ReadUInt16BigEndian(payload[1..]), BinaryPrimitives.ReadUInt16BigEndian(payload[3..])),
            TypeVideoHello when payload.IsEmpty => new VideoHello(),
            TypeCastStopped => new CastStopped(Utf8(payload)),
            TypeTouchFrame => DecodeTouchFrame(payload),
            TypeSetCursorMode when payload.Length == 1 && Enum.IsDefined((CursorMode)payload[0]) => new SetCursorMode((CursorMode)payload[0]),
            TypeCursorAppearance when payload.Length is 8 or 9 && payload[6] <= 100 && (payload[7] & ~1) == 0
                && (payload.Length == 8 || payload[8] is >= CursorAppearance.MinSizePercent and <= CursorAppearance.MaxSizePercent) => new CursorAppearance(
                payload[0] << 16 | payload[1] << 8 | payload[2], payload[3] << 16 | payload[4] << 8 | payload[5], payload[6], payload[7] == 1,
                payload.Length == 9 ? payload[8] : 100),
            TypeFollowCursor when payload.Length == 1 && payload[0] <= 1 => new FollowCursor(payload[0] == 1),
            TypeCursorPosition when payload.Length == 4 => new CursorPosition(
                BinaryPrimitives.ReadUInt16BigEndian(payload), BinaryPrimitives.ReadUInt16BigEndian(payload[2..])),
            TypeDrawOwnCursor when payload.Length == 1 && payload[0] <= 1 => new DrawOwnCursor(payload[0] == 1),
            TypeOwnCursor when payload.Length == 11 => new OwnCursor(
                BinaryPrimitives.ReadUInt16BigEndian(payload), BinaryPrimitives.ReadUInt16BigEndian(payload[2..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[4..]), BinaryPrimitives.ReadUInt16BigEndian(payload[6..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[8..]), payload[10]),
            TypeDrawSystemCursor when payload.Length == 1 && payload[0] <= 1 => new DrawSystemCursor(payload[0] == 1),
            TypeSystemCursorAt when payload.Length == 12 => new SystemCursorAt(
                BinaryPrimitives.ReadUInt16BigEndian(payload), BinaryPrimitives.ReadUInt16BigEndian(payload[2..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[4..]), BinaryPrimitives.ReadUInt16BigEndian(payload[6..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[8..]), BinaryPrimitives.ReadUInt16BigEndian(payload[10..])),
            TypeSystemCursorShape when payload.Length > 12
                && BinaryPrimitives.ReadUInt16BigEndian(payload[2..]) is >= 1 and <= SystemCursorShape.MaxSize and var width
                && BinaryPrimitives.ReadUInt16BigEndian(payload[4..]) is >= 1 and <= SystemCursorShape.MaxSize and var height => new SystemCursorShape(
                BinaryPrimitives.ReadUInt16BigEndian(payload), width, height, BinaryPrimitives.ReadUInt16BigEndian(payload[6..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[8..]), BinaryPrimitives.ReadUInt16BigEndian(payload[10..]), payload[12..].ToArray()),
            TypePing when payload.Length == 1 => new Ping(payload[0]),
            TypePong when payload.Length == 1 => new Pong(payload[0]),
            TypeCursorLabel when payload.Length == 5
                && BinaryPrimitives.ReadUInt16BigEndian(payload) is >= CursorLabel.MinSizePercent and <= CursorLabel.MaxSizePercent and var size =>
                new CursorLabel(size, payload[2] << 16 | payload[3] << 8 | payload[4]),
            TypeClipboardText => new ClipboardText(Utf8(payload)),
            TypeRequestClipboard when payload.IsEmpty => new RequestClipboard(),
            TypeSetClipboardSync when payload.Length == 1 && payload[0] <= 1 => new SetClipboardSync(payload[0] == 1),
            TypeFileOffer when payload.Length >= 12 && BinaryPrimitives.ReadInt32BigEndian(payload) >= 0 => new FileOffer(
                BinaryPrimitives.ReadInt32BigEndian(payload), FileSize(payload[4..]), OnlyText(payload[12..])),
            TypeSendFile when payload.Length >= 8 => DecodeSendFile(payload),
            TypeFetchFile when payload.Length == 4 => new FetchFile(BinaryPrimitives.ReadInt32BigEndian(payload)),
            TypeFileAccepted when payload.IsEmpty => new FileAccepted(),
            TypeFileRefused => new FileRefused(Utf8(payload)),
            TypeFileDone when payload.IsEmpty => new FileDone(),
            TypeRequestWindows when payload.IsEmpty => new RequestWindows(),
            TypeWindowList => DecodeWindowList(payload),
            TypeStartWindowCast when payload.Length == 9 => new StartWindowCast(
                BinaryPrimitives.ReadUInt32BigEndian(payload), BinaryPrimitives.ReadUInt16BigEndian(payload[4..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[6..]), payload[8]),
            TypeWindowCastStarted when payload.Length >= 8 => new WindowCastStarted(
                BinaryPrimitives.ReadUInt32BigEndian(payload), BinaryPrimitives.ReadUInt16BigEndian(payload[4..]),
                BinaryPrimitives.ReadUInt16BigEndian(payload[6..]), OnlyText(payload[8..])),
            TypeWindowState when payload.Length == 1 && Enum.IsDefined((WindowCondition)payload[0]) => new WindowState((WindowCondition)payload[0]),
            TypeSetWindowInFront when payload.Length == 1 && payload[0] <= 1 => new SetWindowInFront(payload[0] == 1),
            TypeListFolder => new ListFolder(Utf8(payload)),
            TypeFolderEntries => DecodeFolderEntries(payload),
            TypeFetchPath when !payload.IsEmpty => new FetchPath(Utf8(payload)),
            _ when KnownTypes.Contains(body[0]) => throw new ProtocolException($"Malformed message of type 0x{body[0]:X2}"),
            _ => new UnknownMessage(body[0]),
        };
    }

    private static PopupMessage DecodePopup(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 5 || (payload[0] & ~PopupFlagFullScreen) != 0)
            throw new ProtocolException("Malformed popup message");
        var fontSize = BinaryPrimitives.ReadUInt16BigEndian(payload[1..]);
        var autoClose = BinaryPrimitives.ReadUInt16BigEndian(payload[3..]);
        var rest = payload[5..];
        var title = ReadUtf8WithLength(ref rest);
        var content = ReadUtf8WithLength(ref rest);
        if (fontSize == 0 || !rest.IsEmpty) throw new ProtocolException("Malformed popup message");
        return new PopupMessage(title, content, fontSize, autoClose == 0 ? null : autoClose, payload[0] == PopupFlagFullScreen);
    }

    private static PairRequest DecodePairRequest(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1 + HashLength || !Enum.IsDefined((PairMethod)payload[0]))
            throw new ProtocolException("Malformed pair request");
        var rest = payload[(1 + HashLength)..];
        var name = ReadUtf8WithLength(ref rest);
        if (!rest.IsEmpty) throw new ProtocolException("Malformed pair request");
        return new PairRequest((PairMethod)payload[0], Convert.ToHexStringLower(payload.Slice(1, HashLength)), name);
    }

    private static byte[] EncodeDisplay(DisplayInfo d) =>
        [checked((byte)d.Id), .. UInt16(d.Width), .. UInt16(d.Height), d.Primary ? (byte)1 : (byte)0, .. Utf8WithLength(d.Name)];

    private static DisplayList DecodeDisplayList(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty) throw new ProtocolException("Malformed display list");
        var count = payload[0];
        var rest = payload[1..];
        var displays = new List<DisplayInfo>(count);
        for (var i = 0; i < count; i++)
        {
            if (rest.Length < 6 || (rest[5] & ~1) != 0) throw new ProtocolException("Malformed display list");
            var (id, width, height, primary) = (rest[0], BinaryPrimitives.ReadUInt16BigEndian(rest[1..]),
                BinaryPrimitives.ReadUInt16BigEndian(rest[3..]), rest[5] == 1);
            rest = rest[6..];
            displays.Add(new DisplayInfo(id, ReadUtf8WithLength(ref rest), width, height, primary));
        }
        if (!rest.IsEmpty) throw new ProtocolException("Malformed display list");
        return new DisplayList(displays);
    }

    private static WindowList DecodeWindowList(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty) throw new ProtocolException("Malformed window list");
        var count = payload[0];
        var rest = payload[1..];
        var windows = new List<WindowInfo>(count);
        for (var i = 0; i < count; i++)
        {
            if (rest.Length < 9 || (rest[8] & ~1) != 0) throw new ProtocolException("Malformed window list");
            var (id, width, height, minimized) = (BinaryPrimitives.ReadUInt32BigEndian(rest), BinaryPrimitives.ReadUInt16BigEndian(rest[4..]),
                BinaryPrimitives.ReadUInt16BigEndian(rest[6..]), rest[8] == 1);
            rest = rest[9..];
            windows.Add(new WindowInfo(id, ReadUtf8WithLength(ref rest), ReadUtf8WithLength(ref rest), width, height, minimized));
        }
        if (!rest.IsEmpty) throw new ProtocolException("Malformed window list");
        return new WindowList(windows);
    }

    private static SendFile DecodeSendFile(ReadOnlySpan<byte> payload)
    {
        var rest = payload[8..];
        var name = ReadUtf8WithLength(ref rest);
        return new SendFile(FileSize(payload), name, rest.IsEmpty ? "" : OnlyText(rest));
    }

    /// <summary>How many bytes of a frame this takes.</summary>
    public static int SizeOf(PcEntry entry) => 21 + Encoding.UTF8.GetByteCount(entry.Name) + Encoding.UTF8.GetByteCount(entry.Path);

    private static byte[] EncodeEntry(PcEntry e) =>
        [(byte)e.Kind, .. Int64(e.Size), .. Int64(e.Time), .. Utf8WithLength(e.Name), .. Utf8WithLength(e.Path)];

    private static FolderEntries DecodeFolderEntries(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3 || payload[0] > 1) throw new ProtocolException("Malformed folder entries");
        var count = BinaryPrimitives.ReadUInt16BigEndian(payload[1..]);
        var rest = payload[3..];
        var entries = new List<PcEntry>(count);
        for (var i = 0; i < count; i++)
        {
            if (rest.Length < 17 || !Enum.IsDefined((PcEntryKind)rest[0])) throw new ProtocolException("Malformed folder entries");
            var (kind, size, time) = ((PcEntryKind)rest[0], BinaryPrimitives.ReadInt64BigEndian(rest[1..]), BinaryPrimitives.ReadInt64BigEndian(rest[9..]));
            rest = rest[17..];
            entries.Add(new PcEntry(kind, ReadUtf8WithLength(ref rest), size, time, ReadUtf8WithLength(ref rest)));
        }
        if (!rest.IsEmpty) throw new ProtocolException("Malformed folder entries");
        return new FolderEntries(payload[0] == 1, entries);
    }

    private static TouchFrame DecodeTouchFrame(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 2 || payload[1] > MaxTouchContacts || payload.Length != 2 + payload[1] * 6)
            throw new ProtocolException("Malformed touch frame");
        var contacts = new List<TouchContact>(payload[1]);
        for (var i = 0; i < payload[1]; i++)
        {
            var c = payload.Slice(2 + i * 6, 6);
            if (c[0] >= MaxTouchContacts || !Enum.IsDefined((TouchPhase)c[1])) throw new ProtocolException("Malformed touch contact");
            contacts.Add(new TouchContact(c[0], (TouchPhase)c[1], BinaryPrimitives.ReadUInt16BigEndian(c[2..]), BinaryPrimitives.ReadUInt16BigEndian(c[4..])));
        }
        return new TouchFrame(payload[0], contacts);
    }

    private static Welcome DecodeWelcome(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1 || (payload[0] & ~WelcomeFlagPaired) != 0) throw new ProtocolException("Malformed welcome");
        var rest = payload[1..];
        var name = ReadUtf8WithLength(ref rest);
        if (!rest.IsEmpty) throw new ProtocolException("Malformed welcome");
        return new Welcome(payload[0] == WelcomeFlagPaired, name);
    }

    private static Announce DecodeAnnounce(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 2 + HashLength) throw new ProtocolException("Malformed announce");
        var rest = payload[(2 + HashLength)..];
        var name = ReadUtf8WithLength(ref rest);
        if (!rest.IsEmpty) throw new ProtocolException("Malformed announce");
        return new Announce(
            BinaryPrimitives.ReadUInt16BigEndian(payload), Convert.ToHexStringLower(payload.Slice(2, HashLength)), name);
    }

    private static long FileSize(ReadOnlySpan<byte> bytes) =>
        BinaryPrimitives.ReadInt64BigEndian(bytes) is >= -1 and var size ? size : throw new ProtocolException("Bad file size");

    /// <summary>A length-prefixed text that must be all there is.</summary>
    private static string OnlyText(ReadOnlySpan<byte> bytes)
    {
        var text = ReadUtf8WithLength(ref bytes);
        return bytes.IsEmpty ? text : throw new ProtocolException("Malformed text field");
    }

    private static byte[] Rgb(int rgb) => [(byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb];

    private static byte[] Hash(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        if (bytes.Length != HashLength) throw new ArgumentException($"Expected {HashLength} bytes of hex, got {bytes.Length}");
        return bytes;
    }

    private static string ReadUtf8WithLength(ref ReadOnlySpan<byte> span)
    {
        if (span.Length < 2) throw new ProtocolException("Malformed text field");
        var length = BinaryPrimitives.ReadUInt16BigEndian(span);
        if (span.Length < 2 + length) throw new ProtocolException("Malformed text field");
        var text = Utf8(span.Slice(2, length));
        span = span[(2 + length)..];
        return text;
    }

    private static byte[] Utf8WithLength(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return [.. UInt16(bytes.Length), .. bytes];
    }

    private static byte[] UInt16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, checked((ushort)value));
        return bytes;
    }

    private static byte[] UInt32(uint value) => Int32(unchecked((int)value));

    private static byte[] Int32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Int64(long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }

    private static MouseButton Button(byte value) =>
        Enum.IsDefined((MouseButton)value) ? (MouseButton)value : throw new ProtocolException($"Unknown button {value}");

    private static string Utf8(ReadOnlySpan<byte> bytes)
    {
        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { throw new ProtocolException("Text is not valid UTF-8"); }
    }

    private static byte[] Int16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, checked((short)value));
        return bytes;
    }
}
