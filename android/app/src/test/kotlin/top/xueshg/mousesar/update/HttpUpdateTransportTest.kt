package top.xueshg.mousesar.update

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.net.InetAddress
import java.net.ServerSocket
import kotlin.concurrent.thread
import kotlin.random.Random

class HttpUpdateTransportTest {
    @get:Rule
    val folder = TemporaryFolder()

    private val file = Random(1).nextBytes(400_000)

    /** Sends [file] in four pieces with pauses between them, as a slow connection does. */
    private fun download(saysSize: Boolean): List<Pair<Long, Long>> = ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { server ->
        thread {
            server.accept().use { socket ->
                val request = socket.getInputStream().bufferedReader()
                while (request.readLine().isNotEmpty()) Unit
                val out = socket.getOutputStream()
                val size = if (saysSize) "Content-Length: ${file.size}\r\n" else ""
                out.write("HTTP/1.1 200 OK\r\n${size}Connection: close\r\n\r\n".toByteArray())
                for (from in file.indices step 100_000) {
                    out.write(file, from, 100_000)
                    out.flush()
                    Thread.sleep(150)
                }
            }
        }
        val told = mutableListOf<Pair<Long, Long>>()
        val dest = folder.newFile()
        HttpUpdateTransport().download("http://127.0.0.1:${server.localPort}/", dest) { done, size -> told += done to size }
        assertArrayEquals(file, dest.readBytes())
        told
    }

    @Test
    fun `a download tells how far it is`() {
        val told = download(saysSize = true)

        assertEquals(0L to 400_000L, told.first())
        assertEquals(400_000L to 400_000L, told.last())
        assertEquals(told.sortedBy { it.first }, told)
        assertTrue("$told", told.count { it.first in 1..399_999 } >= 2)
    }

    @Test
    fun `where the size is not known, it tells how much is there`() {
        assertEquals(400_000L to -1L, download(saysSize = false).last())
    }
}
