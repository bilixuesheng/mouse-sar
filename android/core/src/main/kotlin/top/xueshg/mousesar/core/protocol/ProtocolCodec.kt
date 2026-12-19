package top.xueshg.mousesar.core.protocol

import java.io.DataInputStream
import java.io.EOFException
import java.io.InputStream
import java.nio.ByteBuffer

/**
 * Encodes and decodes protocol frames: u16 length (big-endian, excluding itself) | u8 type | payload.
 * The byte-level source of truth is protocol/golden-samples.txt.
 */
object ProtocolCodec {
    const val CURRENT_VERSION = 0
    const val DEFAULT_PORT = 47800

    private const val TYPE_HANDSHAKE: Byte = 0x01
    private const val TYPE_RELATIVE_MOVE: Byte = 0x02
    private const val TYPE_BUTTON_DOWN: Byte = 0x03
    private const val TYPE_BUTTON_UP: Byte = 0x04
    private const val TYPE_SCROLL: Byte = 0x05
    private const val TYPE_ZOOM: Byte = 0x06
    private val MAGIC = "MSAR".toByteArray(Charsets.US_ASCII)

    fun encode(message: Message): ByteArray {
        val body = when (message) {
            is Handshake -> byteArrayOf(TYPE_HANDSHAKE) + MAGIC + byteArrayOf(message.version.toUByteChecked())
            is RelativeMove -> ByteBuffer.allocate(5).put(TYPE_RELATIVE_MOVE)
                .putShort(message.dx.toShortChecked()).putShort(message.dy.toShortChecked()).array()
            is ButtonDown -> byteArrayOf(TYPE_BUTTON_DOWN, message.button.code.toByte())
            is ButtonUp -> byteArrayOf(TYPE_BUTTON_UP, message.button.code.toByte())
            is Scroll -> ByteBuffer.allocate(5).put(TYPE_SCROLL)
                .putShort(message.dx.toShortChecked()).putShort(message.dy.toShortChecked()).array()
            is Zoom -> ByteBuffer.allocate(3).put(TYPE_ZOOM).putShort(message.delta.toShortChecked()).array()
        }
        return ByteBuffer.allocate(body.size + 2).putShort(body.size.toShort()).put(body).array()
    }

    /** Decodes one complete frame, including its length prefix. */
    fun decode(frame: ByteArray): Message {
        if (frame.size < 3 || ByteBuffer.wrap(frame).getShort().toInt() and 0xFFFF != frame.size - 2) {
            throw ProtocolException("Frame length does not match its prefix")
        }
        return decodeBody(frame.copyOfRange(2, frame.size))
    }

    /** Reads the next frame; returns null when the stream ends cleanly between frames. */
    fun readFrame(input: InputStream): Message? {
        val first = input.read()
        if (first < 0) return null
        val data = DataInputStream(input)
        try {
            val body = ByteArray((first shl 8) or data.readUnsignedByte())
            data.readFully(body)
            return decodeBody(body)
        } catch (e: EOFException) {
            throw ProtocolException("Stream ended inside a frame")
        }
    }

    private fun decodeBody(body: ByteArray): Message {
        if (body.isEmpty()) throw ProtocolException("Empty frame")
        val payload = ByteBuffer.wrap(body, 1, body.size - 1)
        val size = body.size - 1
        return when {
            body[0] == TYPE_HANDSHAKE && size == 5 && body.copyOfRange(1, 5).contentEquals(MAGIC) ->
                Handshake(body[5].toInt() and 0xFF)
            body[0] == TYPE_RELATIVE_MOVE && size == 4 ->
                RelativeMove(payload.getShort().toInt(), payload.getShort().toInt())
            body[0] == TYPE_BUTTON_DOWN && size == 1 -> ButtonDown(button(body[1]))
            body[0] == TYPE_BUTTON_UP && size == 1 -> ButtonUp(button(body[1]))
            body[0] == TYPE_SCROLL && size == 4 -> Scroll(payload.getShort().toInt(), payload.getShort().toInt())
            body[0] == TYPE_ZOOM && size == 2 -> Zoom(payload.getShort().toInt())
            else -> throw ProtocolException("Malformed or unknown message type 0x%02X".format(body[0]))
        }
    }

    private fun button(code: Byte) =
        MouseButton.entries.firstOrNull { it.code == code.toInt() } ?: throw ProtocolException("Unknown button $code")

    private fun Int.toShortChecked(): Short {
        require(this in Short.MIN_VALUE..Short.MAX_VALUE) { "$this does not fit in i16" }
        return toShort()
    }

    private fun Int.toUByteChecked(): Byte {
        require(this in 0..255) { "$this does not fit in u8" }
        return toByte()
    }
}
