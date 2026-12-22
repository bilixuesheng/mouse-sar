package top.xueshg.mousesar.core.transfer

import top.xueshg.mousesar.core.protocol.ProtocolException
import java.io.DataInputStream
import java.io.EOFException
import java.io.InputStream
import java.io.OutputStream

/**
 * A file's contents on a file connection: chunks of u32 length (big-endian) | data, ended by a zero length. So the
 * receiving side can tell a whole file from one that broke off, also when nobody knew its size beforehand.
 */
object FileChunks {
    private const val MAX_CHUNK = 1 shl 20
    private const val CHUNK_SIZE = 128 * 1024

    /** Sends everything in [from] and returns how many bytes that were; [progress] gets the bytes sent so far. */
    fun send(from: InputStream, to: OutputStream, progress: (Long) -> Unit): Long {
        val buffer = ByteArray(CHUNK_SIZE + 4)
        var total = 0L
        while (true) {
            val read = from.read(buffer, 4, CHUNK_SIZE)
            if (read < 0) break
            if (read == 0) continue
            putLength(buffer, read)
            to.write(buffer, 0, read + 4)
            total += read
            progress(total)
        }
        putLength(buffer, 0)
        to.write(buffer, 0, 4)
        to.flush()
        return total
    }

    /** Stores everything up to the end mark in [to] and returns how many bytes that were; [EOFException] if it broke off. */
    fun receive(from: InputStream, to: OutputStream, progress: (Long) -> Unit): Long {
        val data = DataInputStream(from)
        val buffer = ByteArray(CHUNK_SIZE)
        var total = 0L
        while (true) {
            var left = data.readInt()
            if (left == 0) return total
            if (left !in 0..MAX_CHUNK) throw ProtocolException("Bad chunk of $left bytes")
            while (left > 0) {
                val read = from.read(buffer, 0, minOf(left, CHUNK_SIZE))
                if (read < 0) throw EOFException()
                to.write(buffer, 0, read)
                left -= read
                total += read
                progress(total)
            }
        }
    }

    private fun putLength(buffer: ByteArray, length: Int) {
        for (i in 0..3) buffer[i] = (length shr (24 - 8 * i)).toByte()
    }
}
