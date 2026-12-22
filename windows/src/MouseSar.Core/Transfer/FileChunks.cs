using System.Buffers;
using System.Buffers.Binary;
using MouseSar.Core.Protocol;

namespace MouseSar.Core.Transfer;

/// <summary>
/// A file's contents on a file connection: chunks of u32 length (big-endian) | data, ended by a zero length. So the
/// receiving side can tell a whole file from one that broke off, also when nobody knew its size beforehand.
/// </summary>
public static class FileChunks
{
    public const int MaxChunk = 1 << 20;
    private const int ChunkSize = 128 * 1024;

    /// <summary>Sends everything in <paramref name="from"/>; <paramref name="progress"/> gets the bytes sent so far.</summary>
    public static void Send(Stream from, Stream to, Action<long> progress)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSize + 4);
        try
        {
            long total = 0;
            int read;
            while ((read = from.Read(buffer, 4, ChunkSize)) > 0)
            {
                BinaryPrimitives.WriteInt32BigEndian(buffer, read);
                to.Write(buffer, 0, read + 4);
                progress(total += read);
            }
            BinaryPrimitives.WriteInt32BigEndian(buffer, 0);
            to.Write(buffer, 0, 4);
            to.Flush();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Stores everything up to the end mark in <paramref name="to"/> and returns how many bytes that were.</summary>
    /// <exception cref="EndOfStreamException">The connection ended before the file did.</exception>
    public static long Receive(Stream from, Stream to, Action<long> progress)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            long total = 0;
            while (true)
            {
                from.ReadExactly(buffer, 0, 4);
                var left = BinaryPrimitives.ReadInt32BigEndian(buffer);
                if (left == 0) return total;
                if (left is < 0 or > MaxChunk) throw new ProtocolException($"Bad chunk of {left} bytes");
                while (left > 0)
                {
                    var read = from.Read(buffer, 0, Math.Min(left, ChunkSize));
                    if (read == 0) throw new EndOfStreamException();
                    to.Write(buffer, 0, read);
                    left -= read;
                    progress(total += read);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
