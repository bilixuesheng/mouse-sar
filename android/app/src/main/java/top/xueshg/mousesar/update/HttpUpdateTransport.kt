package top.xueshg.mousesar.update

import top.xueshg.mousesar.core.update.UpdateTransport
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** Real HTTP transport for the 更新器 (blocking; the caller runs it on Dispatchers.IO). */
class HttpUpdateTransport : UpdateTransport {
    override fun fetchText(url: String): String = open(url, readTimeoutMs = 10_000).run {
        try { inputStream.bufferedReader().use { it.readText() } } finally { disconnect() }
    }

    override fun download(url: String, dest: File, progress: (done: Long, size: Long) -> Unit) {
        val connection = open(url, readTimeoutMs = 30_000)
        try {
            val size = connection.contentLengthLong
            val buffer = ByteArray(1 shl 16)
            var done = 0L
            var told = System.nanoTime()
            progress(0, size)
            connection.inputStream.use { input ->
                dest.outputStream().use { output ->
                    while (true) {
                        val read = input.read(buffer)
                        if (read < 0) break
                        output.write(buffer, 0, read)
                        done += read
                        val now = System.nanoTime()
                        if (now - told < TELL_EVERY_NS) continue
                        told = now
                        progress(done, size)
                    }
                }
            }
            progress(done, size)
        } finally {
            connection.disconnect()
        }
    }

    private fun open(url: String, readTimeoutMs: Int): HttpURLConnection {
        val connection = URL(url).openConnection() as HttpURLConnection
        connection.connectTimeout = 10_000
        connection.readTimeout = readTimeoutMs
        connection.setRequestProperty("User-Agent", "MouseSar-Updater")
        connection.setRequestProperty("Accept-Encoding", "identity") // a compressed answer does not say how long the file is
        if (connection.responseCode !in 200..299) {
            connection.disconnect()
            throw IOException("HTTP ${connection.responseCode}")
        }
        return connection
    }

    private companion object {
        const val TELL_EVERY_NS = 100_000_000L
    }
}
