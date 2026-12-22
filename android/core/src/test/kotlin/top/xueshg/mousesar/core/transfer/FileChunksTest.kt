package top.xueshg.mousesar.core.transfer

import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.ProtocolException
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.EOFException

class FileChunksTest {
    private fun sent(contents: ByteArray) = ByteArrayOutputStream().also { FileChunks.send(ByteArrayInputStream(contents), it) {} }.toByteArray()

    @Test
    fun `small contents have the bytes the protocol says`() {
        assertArrayEquals(byteArrayOf(0, 0, 0, 3, 7, 8, 9, 0, 0, 0, 0), sent(byteArrayOf(7, 8, 9)))
        assertArrayEquals(ByteArray(4), sent(ByteArray(0)))
    }

    @Test
    fun `large contents come through whole, with progress`() {
        val contents = ByteArray(300_001) { it.toByte() }
        val stored = ByteArrayOutputStream()
        var last = 0L

        val size = FileChunks.receive(ByteArrayInputStream(sent(contents)), stored) { last = it }

        assertArrayEquals(contents, stored.toByteArray())
        assertEquals(300_001L, size)
        assertEquals(300_001L, last)
    }

    @Test
    fun `contents that break off are not taken for a whole file`() {
        val whole = sent(byteArrayOf(1, 2, 3))
        for (length in 0 until whole.size) {
            assertThrows(EOFException::class.java) { FileChunks.receive(ByteArrayInputStream(whole.copyOf(length)), ByteArrayOutputStream()) {} }
        }
    }

    @Test
    fun `a chunk of impossible size is refused`() {
        assertThrows(ProtocolException::class.java) { FileChunks.receive(ByteArrayInputStream(byteArrayOf(-1, 0, 0, 0)), ByteArrayOutputStream()) {} }
    }
}
