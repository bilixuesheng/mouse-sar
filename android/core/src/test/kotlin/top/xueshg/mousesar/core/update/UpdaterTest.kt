package top.xueshg.mousesar.core.update

import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.assertThrows
import org.junit.jupiter.api.io.TempDir
import org.junit.jupiter.params.ParameterizedTest
import org.junit.jupiter.params.provider.CsvSource
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.security.MessageDigest
import java.util.Collections

class UpdaterTest {
    private val api = "https://api.github.com/repos/bilixuesheng/mouse-sar/releases/latest"
    private val release = "https://github.com/bilixuesheng/mouse-sar/releases/download/v1.3.0/"
    private val asset = "MouseSar-1.3.0-android.apk"
    private val good = "the real apk".toByteArray()
    private val sums = "${sha256(good)}  $asset\n0000  MouseSar-1.3.0-win-x64-setup.exe\n"

    @TempDir
    lateinit var dir: File
    private val dest get() = File(dir, asset)
    private val net = FakeTransport()

    @ParameterizedTest
    @CsvSource("v1.3.0, 1.2.9, 1.3.0", "v1.10.0, 1.9.0, 1.10.0", "v2.0.0, 1.99.99, 2.0.0")
    fun `a newer release is reported`(tag: String, current: String, expected: String) {
        net.texts[api] = """{"url":"x","tag_name": "$tag","assets":[{"name":"a"}]}""" to 0L

        assertEquals(expected, Updater(net).checkForUpdate(AppVersion.parse(current))?.toString())
    }

    @ParameterizedTest
    @CsvSource("v1.2.3, 1.2.3", "v1.2.3, 1.2.4")
    fun `the same or an older release is not an update`(tag: String, current: String) {
        net.texts[api] = """{"tag_name":"$tag"}""" to 0L

        assertNull(Updater(net).checkForUpdate(AppVersion.parse(current)))
    }

    @Test
    fun `before the first release the user is told so instead of an http error`() {
        net.missing += api

        val e = assertThrows<UpdateFailedException> { Updater(net).checkForUpdate(AppVersion(1, 2, 3)) }

        assertTrue("还没有发布过" in e.message!!)
    }

    /** Serves the release from [source] ("" = GitHub 直连, else a mirror prefix). */
    private fun serve(source: String, probeMs: Long, apk: ByteArray = good) {
        net.texts[source + release + "SHA256SUMS.txt"] = sums to probeMs
        net.files[source + release + asset] = apk
    }

    private fun download(vararg mirrors: String) = Updater(net, mirrors.toList()).download(AppVersion(1, 3, 0), asset, dest)

    @Test
    fun `the fastest source is used for the download`() {
        serve("", probeMs = 500)
        serve("https://slow.example/", probeMs = 200)
        serve("https://fast.example/", probeMs = 50)

        val used = download("https://slow.example/", "https://fast.example/")

        assertEquals("https://fast.example/$release$asset", used)
        assertEquals(listOf("https://fast.example/$release$asset"), net.downloads)
        assertArrayEquals(good, dest.readBytes())
    }

    @Test
    fun `a tampered download fails verification and the next fastest source is used`() {
        serve("", probeMs = 500)
        serve("https://evil.example/", probeMs = 10, apk = "malware".toByteArray())
        serve("https://ok.example/", probeMs = 80)

        val used = download("https://evil.example/", "https://ok.example/")

        assertEquals("https://ok.example/$release$asset", used)
        assertEquals(listOf("https://evil.example/$release$asset", "https://ok.example/$release$asset"), net.downloads)
        assertArrayEquals(good, dest.readBytes())
    }

    @Test
    fun `a mirror cannot vouch for its own tampered file when github is reachable`() {
        val malware = "malware".toByteArray()
        serve("", probeMs = 900)
        serve("https://evil.example/", probeMs = 10, apk = malware)
        net.texts["https://evil.example/${release}SHA256SUMS.txt"] = "${sha256(malware)}  $asset\n" to 10L

        val used = download("https://evil.example/")

        assertEquals(release + asset, used)
        assertArrayEquals(good, dest.readBytes())
    }

    @Test
    fun `unreachable sources are skipped and mirror prefixes need no trailing slash`() {
        serve("https://ok.example/", probeMs = 300) // GitHub 直连 is unreachable

        val used = download("https://down.example/", "https://ok.example")

        assertEquals("https://ok.example/$release$asset", used)
        assertEquals(listOf("https://ok.example/$release$asset"), net.downloads)
    }

    @Test
    fun `when every source gives a bad file the update fails and nothing is left behind`() {
        serve("", probeMs = 100, apk = "truncated".toByteArray())
        serve("https://evil.example/", probeMs = 10, apk = "malware".toByteArray())

        assertThrows<UpdateFailedException> { download("https://evil.example/") }

        assertEquals(2, net.downloads.size)
        assertFalse(dest.exists())
    }

    @Test
    fun `without custom mirrors github and the built in mirrors are all tried`() {
        assertThrows<UpdateFailedException> { Updater(net).download(AppVersion(1, 3, 0), asset, dest) }

        assertEquals(
            (listOf("") + Updater.BUILT_IN_MIRRORS).map { it + release + "SHA256SUMS.txt" }.sorted(),
            net.fetched.sorted(),
        )
    }

    private fun sha256(bytes: ByteArray) =
        MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

    private class FakeTransport : UpdateTransport {
        val texts = mutableMapOf<String, Pair<String, Long>>()
        val files = mutableMapOf<String, ByteArray>()
        val downloads = mutableListOf<String>()
        val missing = mutableSetOf<String>()
        val fetched: MutableList<String> = Collections.synchronizedList(mutableListOf())

        override fun fetchText(url: String): TimedText {
            fetched += url
            if (url in missing) throw FileNotFoundException(url)
            val (body, ms) = texts[url] ?: throw IOException(url)
            return TimedText(body, ms)
        }

        override fun download(url: String, dest: File) {
            downloads += url
            dest.writeBytes(files[url] ?: throw IOException(url))
        }
    }
}
