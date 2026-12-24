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
import java.io.IOException
import java.security.KeyFactory
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.Signature
import java.security.interfaces.RSAPublicKey
import java.security.spec.X509EncodedKeySpec
import java.util.Base64
import java.util.Collections
import java.util.concurrent.CountDownLatch

class UpdaterTest {
    private val latest = "https://github.com/bilixuesheng/mouse-sar/releases/latest/download/SHA256SUMS.txt"
    private val release = "https://github.com/bilixuesheng/mouse-sar/releases/download/v1.3.0/"
    private val asset = "MouseSar-1.3.0-android.apk"
    private val good = "the real apk".toByteArray()
    private val published = Release(AppVersion(1, 3, 0), mapOf(asset to sha256(good)))

    private val keys = newKeys()

    @TempDir
    lateinit var dir: File
    private val dest get() = File(dir, asset)
    private val net = FakeTransport()

    /** Says that [version] is the latest, through [source]. */
    private fun announce(version: String, source: String = "", afterMs: Long = 0, by: KeyPair = keys) {
        val list = "0000  MouseSar-$version-android.apk\n"
        net.texts[source + latest] = list to { Thread.sleep(afterMs) }
        net.texts["$source$latest.sig"] = sign(list, by) to { Thread.sleep(afterMs) }
    }

    private fun updater(vararg mirrors: String) = Updater(net, mirrors.toList(), pem(keys))

    @ParameterizedTest
    @CsvSource("1.3.0, 1.2.9", "1.10.0, 1.9.0", "2.0.0, 1.99.99")
    fun `a newer release is reported`(released: String, current: String) {
        announce(released)

        assertEquals(released, updater().checkForUpdate(AppVersion.parse(current))?.version?.toString())
    }

    @ParameterizedTest
    @CsvSource("1.2.3, 1.2.3", "1.2.3, 1.2.4")
    fun `the same or an older release is not an update`(released: String, current: String) {
        announce(released)

        assertNull(updater().checkForUpdate(AppVersion.parse(current)))
    }

    @Test
    fun `a mirror is enough where github cannot be reached`() {
        announce("1.3.0", "https://ok.example/")

        assertEquals("1.3.0", updater("https://ok.example/").checkForUpdate(AppVersion(1, 2, 3))?.version?.toString())
    }

    @Test
    fun `a mirror that still has an older release does not hide the new one`() {
        announce("1.3.0", afterMs = 300)
        announce("1.2.3", "https://stale.example/")

        assertEquals("1.3.0", updater("https://stale.example/").checkForUpdate(AppVersion(1, 2, 3))?.version?.toString())
    }

    @Test
    fun `a list that somebody else has signed is not taken`() {
        announce("9.9.9", "https://evil.example/", by = newKeys())

        val e = assertThrows<UpdateFailedException> { updater("https://evil.example/").checkForUpdate(AppVersion(1, 2, 3)) }

        assertTrue("签名不对" in e.message!!)
    }

    @Test
    fun `with neither github nor a mirror the user is told so`() {
        val e = assertThrows<UpdateFailedException> { updater("https://down.example/").checkForUpdate(AppVersion(1, 2, 3)) }

        assertTrue("都连不上" in e.message!!)
    }

    @Test
    fun `the key of the releases is one that lists can be checked with`() {
        announce("9.9.9")

        val e = assertThrows<UpdateFailedException> { Updater(net, emptyList()).checkForUpdate(AppVersion(1, 2, 3)) }

        assertTrue("签名不对" in e.message!!) // it is signed for the key of this test
        assertEquals(4096, (KeyFactory.getInstance("RSA").generatePublic(X509EncodedKeySpec(Base64.getMimeDecoder().decode(
            Updater::class.java.getResource("/release-key.pem")!!.readText().lines().filterNot { it.startsWith("-") }.joinToString(""),
        ))) as RSAPublicKey).modulus.bitLength())
    }

    /**
     * Serves the release from [source] ("" = GitHub 直连, else a mirror prefix). It answers the [place]th: once so many others
     * have been downloaded from, however slow the machine is.
     */
    private fun serve(source: String, place: Int, apk: ByteArray = good) {
        net.texts[source + release + "SHA256SUMS.txt"] = "" to { if (place > 0) net.tried[place - 1].await() }
        net.files[source + release + asset] = apk
    }

    private fun download(vararg mirrors: String) = updater(*mirrors).download(published, asset, dest)

    @Test
    fun `the fastest source is used for the download`() {
        serve("", place = 2)
        serve("https://slow.example/", place = 1)
        serve("https://fast.example/", place = 0)

        val used = download("https://slow.example/", "https://fast.example/")

        assertEquals("https://fast.example/$release$asset", used)
        assertEquals(listOf("https://fast.example/$release$asset"), net.downloads)
        assertArrayEquals(good, dest.readBytes())
    }

    @Test
    fun `a tampered download fails verification and the next fastest source is used`() {
        serve("", place = 2)
        serve("https://evil.example/", place = 0, apk = "malware".toByteArray())
        serve("https://ok.example/", place = 1)

        val told = mutableListOf<Pair<Long, Long>>()
        val used = updater("https://evil.example/", "https://ok.example/").download(published, asset, dest) { done, size -> told += done to size }

        assertEquals("https://ok.example/$release$asset", used)
        assertEquals(listOf("https://evil.example/$release$asset", "https://ok.example/$release$asset"), net.downloads)
        assertEquals(listOf(7L to 7L, 12L to 12L), told)
        assertArrayEquals(good, dest.readBytes())
    }

    @Test
    fun `unreachable sources are skipped and mirror prefixes need no trailing slash`() {
        serve("https://ok.example/", place = 0) // GitHub 直连 is unreachable

        val used = download("https://down.example/", "https://ok.example")

        assertEquals("https://ok.example/$release$asset", used)
        assertEquals(listOf("https://ok.example/$release$asset"), net.downloads)
    }

    @Test
    fun `when every source gives a bad file the update fails and nothing is left behind`() {
        serve("", place = 1, apk = "truncated".toByteArray())
        serve("https://evil.example/", place = 0, apk = "malware".toByteArray())

        assertThrows<UpdateFailedException> { download("https://evil.example/") }

        assertEquals(2, net.downloads.size)
        assertFalse(dest.exists())
    }

    @Test
    fun `without custom mirrors github and the built in mirrors are all tried`() {
        assertThrows<UpdateFailedException> { Updater(net).download(published, asset, dest) }

        assertEquals(
            (listOf("") + Updater.BUILT_IN_MIRRORS).map { it + release + "SHA256SUMS.txt" }.sorted(),
            net.fetched.sorted(),
        )
    }

    private fun sha256(bytes: ByteArray) =
        MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

    private fun newKeys(): KeyPair = KeyPairGenerator.getInstance("RSA").apply { initialize(2048) }.generateKeyPair()

    private fun pem(keys: KeyPair) =
        "-----BEGIN PUBLIC KEY-----\n" + Base64.getMimeEncoder().encodeToString(keys.public.encoded) + "\n-----END PUBLIC KEY-----\n"

    private fun sign(text: String, keys: KeyPair): String = Signature.getInstance("SHA256withRSA").run {
        initSign(keys.private)
        update(text.toByteArray())
        Base64.getEncoder().encodeToString(sign()) + "\n"
    }

    private class FakeTransport : UpdateTransport {
        val texts = mutableMapOf<String, Pair<String, () -> Unit>>()
        val files = mutableMapOf<String, ByteArray>()
        val downloads = mutableListOf<String>()

        /** Open with the first download, the second and so on. */
        val tried = List(3) { CountDownLatch(1) }
        val fetched: MutableList<String> = Collections.synchronizedList(mutableListOf())

        override fun fetchText(url: String): String {
            fetched += url
            val (body, wait) = texts[url] ?: throw IOException(url)
            wait()
            return body
        }

        override fun download(url: String, dest: File, progress: (Long, Long) -> Unit) {
            downloads += url
            tried.getOrNull(downloads.size - 1)?.countDown()
            val bytes = files[url] ?: throw IOException(url)
            dest.writeBytes(bytes)
            progress(bytes.size.toLong(), bytes.size.toLong())
        }
    }
}
