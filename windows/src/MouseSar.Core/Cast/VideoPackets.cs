using System.Buffers.Binary;

namespace MouseSar.Core.Cast;

/// <summary>
/// A packet on the 投屏 video connection, from the 电脑端. Framing differs from control frames because frames can be
/// large: u32 length (big-endian, excluding itself) | u8 kind | payload. Samples: protocol/video-samples.txt.
/// </summary>
public abstract record VideoPacket;

/// <summary>The size of the frames that follow; sent before the first frame and whenever the size changes.</summary>
public sealed record VideoFormat(int Width, int Height) : VideoPacket;

/// <summary>One H.264 access unit in Annex B form (start codes); a keyframe carries its SPS and PPS.</summary>
public sealed record VideoFrame(bool Keyframe, long PtsMicros, byte[] Data) : VideoPacket
{
    public bool Equals(VideoFrame? other) =>
        other is not null && Keyframe == other.Keyframe && PtsMicros == other.PtsMicros && Data.AsSpan().SequenceEqual(other.Data);

    public override int GetHashCode() => HashCode.Combine(Keyframe, PtsMicros, Data.Length);
}

public static class VideoPackets
{
    private const byte KindFormat = 0x01;
    private const byte KindFrame = 0x02;
    private const int MaxPacket = 16 * 1024 * 1024;

    public static byte[] Encode(VideoPacket packet)
    {
        var body = packet switch
        {
            VideoFormat f => [KindFormat, .. U16(f.Width), .. U16(f.Height)],
            VideoFrame f => Frame(f),
            _ => throw new ArgumentException($"Unsupported packet {packet}"),
        };
        var bytes = new byte[body.Length + 4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)body.Length);
        body.CopyTo(bytes, 4);
        return bytes;
    }

    /// <summary>Reads one packet; null when the stream ends cleanly between packets.</summary>
    public static VideoPacket? Read(Stream stream)
    {
        Span<byte> prefix = stackalloc byte[4];
        var read = stream.ReadAtLeast(prefix, 4, throwOnEndOfStream: false);
        if (read == 0) return null;
        if (read < 4) throw new EndOfStreamException("Stream ended inside a packet");
        var length = BinaryPrimitives.ReadUInt32BigEndian(prefix);
        if (length is 0 or > MaxPacket) throw new InvalidDataException("Bad video packet length");
        var body = new byte[length];
        stream.ReadExactly(body);
        return body[0] switch
        {
            KindFormat when length == 5 => new VideoFormat(BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(1)), BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(3))),
            KindFrame when length >= 10 && (body[1] & ~1) == 0 =>
                new VideoFrame(body[1] == 1, BinaryPrimitives.ReadInt64BigEndian(body.AsSpan(2)), body[10..]),
            _ => throw new InvalidDataException($"Unknown video packet kind 0x{body[0]:X2}"),
        };
    }

    private static byte[] Frame(VideoFrame f)
    {
        var body = new byte[10 + f.Data.Length];
        body[0] = KindFrame;
        body[1] = f.Keyframe ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(body.AsSpan(2), f.PtsMicros);
        f.Data.CopyTo(body, 10);
        return body;
    }

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, checked((ushort)value));
        return bytes;
    }
}
