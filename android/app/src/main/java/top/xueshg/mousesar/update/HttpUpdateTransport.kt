package top.xueshg.mousesar.update

import top.xueshg.mousesar.core.update.TimedText
import top.xueshg.mousesar.core.update.UpdateTransport
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** Real HTTP transport for the 更新器 (blocking; the caller runs it on Dispatchers.IO). */
class HttpUpdateTransport : UpdateTransport {
    override fun fetchText(url: String): TimedText {
        val start = System.nanoTime()
        val body = open(url, readTimeoutMs = 10_000).run {
            try { inputStream.bufferedReader().use { it.readText() } } finally { disconnect() }
        }
        return TimedText(body, (System.nanoTime() - start) / 1_000_000)
    }

    override fun download(url: String, dest: File) {
        val connection = open(url, readTimeoutMs = 30_000)
        try {
            connection.inputStream.use { input -> dest.outputStream().use { input.copyTo(it) } }
        } finally {
            connection.disconnect()
        }
    }

    private fun open(url: String, readTimeoutMs: Int): HttpURLConnection {
        val connection = URL(url).openConnection() as HttpURLConnection
        connection.connectTimeout = 10_000
        connection.readTimeout = readTimeoutMs
        connection.setRequestProperty("User-Agent", "MouseSar-Updater") // GitHub's API rejects requests without one
        if (connection.responseCode !in 200..299) {
            connection.disconnect()
            if (connection.responseCode == 404) throw FileNotFoundException("HTTP 404")
            throw IOException("HTTP ${connection.responseCode}")
        }
        return connection
    }
}
