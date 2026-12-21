package top.xueshg.mousesar.core.cast

import java.io.DataInputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.nio.ByteBuffer

/**
 * A packet on the 投屏 video connection, from the 电脑端: u32 length (big-endian, excluding itself) | u8 kind | payload.
 * Samples: protocol/video-samples.txt.
 */
sealed interface VideoPacket

/** The size of the frames that follow. */
data class VideoFormat(val width: Int, val height: Int) : VideoPacket

/** One H.264 access unit in Annex B form; a keyframe carries its SPS and PPS. */
class VideoFrame(val keyframe: Boolean, val ptsMicros: Long, val data: ByteArray) : VideoPacket {
    override fun equals(other: Any?) =
        other is VideoFrame && keyframe == other.keyframe && ptsMicros == other.ptsMicros && data.contentEquals(other.data)

    override fun hashCode() = (keyframe.hashCode() * 31 + ptsMicros.hashCode()) * 31 + data.size

    override fun toString() = "VideoFrame(keyframe=$keyframe, ptsMicros=$ptsMicros, ${data.size} bytes)"
}

object VideoPackets {
    private const val KIND_FORMAT: Byte = 0x01
    private const val KIND_FRAME: Byte = 0x02
    private const val MAX_PACKET = 16 * 1024 * 1024

    fun encode(packet: VideoPacket): ByteArray {
        val body = when (packet) {
            is VideoFormat -> ByteBuffer.allocate(5).put(KIND_FORMAT).putShort(packet.width.toShort()).putShort(packet.height.toShort()).array()
            is VideoFrame -> ByteBuffer.allocate(10 + packet.data.size).put(KIND_FRAME).put(if (packet.keyframe) 1 else 0)
                .putLong(packet.ptsMicros).put(packet.data).array()
        }
        return ByteBuffer.allocate(4 + body.size).putInt(body.size).put(body).array()
    }

    /** Reads one packet; null when the stream ends cleanly between packets. */
    fun read(input: InputStream): VideoPacket? {
        val first = input.read()
        if (first < 0) return null
        val data = DataInputStream(input)
        try {
            val length = (first shl 24) or (data.readUnsignedByte() shl 16) or (data.readUnsignedByte() shl 8) or data.readUnsignedByte()
            if (length <= 0 || length > MAX_PACKET) throw IOException("Bad video packet length $length")
            val body = ByteArray(length)
            data.readFully(body)
            val buffer = ByteBuffer.wrap(body, 1, length - 1)
            return when {
                body[0] == KIND_FORMAT && length == 5 ->
                    VideoFormat(buffer.getShort().toInt() and 0xFFFF, buffer.getShort().toInt() and 0xFFFF)
                body[0] == KIND_FRAME && length >= 10 && (body[1].toInt() and 1.inv()) == 0 ->
                    VideoFrame(body[1].toInt() == 1, ByteBuffer.wrap(body, 2, 8).getLong(), body.copyOfRange(10, length))
                else -> throw IOException("Unknown video packet kind ${body[0]}")
            }
        } catch (e: EOFException) {
            throw IOException("Stream ended inside a video packet")
        }
    }
}
