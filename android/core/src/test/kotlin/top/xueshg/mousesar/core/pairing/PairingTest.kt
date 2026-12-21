package top.xueshg.mousesar.core.pairing

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.TestFactory
import java.io.File

/** Every line of protocol/pairing-samples.txt, plus QR parsing edge cases. */
class PairingTest {
    private val samples = File(System.getProperty("mousesar.pairingSamples")).readLines()
        .filter { it.isNotBlank() && !it.startsWith("#") }
        .map { line -> line.split("|").let { it[0].trim() to it[1].trim() } }

    private fun fields(sample: String) = sample.split(" ").drop(1).filter { it.isNotEmpty() }
        .associate { it.substringBefore("=") to it.substringAfter("=").replace("%20", " ") }

    @TestFactory
    fun `proof matches the samples`() = samples.filter { it.first.startsWith("PairingProof ") }.map { (sample, expected) ->
        DynamicTest.dynamicTest(sample) {
            val f = fields(sample)
            val (kind, value) = f.getValue("secret").split(":")
            val secret = if (kind == "pin") PairingCrypto.pinSecret(value) else value.hexToBytes()
            assertEquals(expected, PairingCrypto.proof(secret, f.getValue("client"), f.getValue("server")))
        }
    }

    @TestFactory
    fun `qr uri matches the samples both ways`() = samples.filter { it.first.startsWith("PairingUri ") }.map { (sample, uri) ->
        DynamicTest.dynamicTest(sample) {
            val f = fields(sample)
            val invite = PairingInvite(
                f.getValue("pcName"), f.getValue("hosts").split(","), f.getValue("port").toInt(),
                f.getValue("fingerprint"), f.getValue("token"),
            )
            assertEquals(uri, invite.format())
            assertEquals(invite, PairingInvite.parse(uri))
        }
    }

    @Test
    fun `parsing ignores parameter order and unknown parameters`() {
        val fp = "ab".repeat(32)
        val invite = PairingInvite.parse("msar://pair?t=${"cd".repeat(16)}&x=1&p=47800&f=$fp&h=10.0.0.2&n=PC&v=0")

        assertEquals(PairingInvite("PC", listOf("10.0.0.2"), 47800, fp, "cd".repeat(16)), invite)
    }

    @Test
    fun `anything that is not a valid pairing code parses to null`() {
        val fp = "ab".repeat(32)
        val token = "cd".repeat(16)
        assertNull(PairingInvite.parse("https://example.com"))
        assertNull(PairingInvite.parse("msar://pair?v=0&n=PC&h=10.0.0.2&p=47800&f=$fp"))
        assertNull(PairingInvite.parse("msar://pair?v=0&n=PC&h=10.0.0.2&p=99999&f=$fp&t=$token"))
        assertNull(PairingInvite.parse("msar://pair?v=0&n=PC&h=10.0.0.2&p=47800&f=xyz&t=$token"))
        assertNull(PairingInvite.parse("msar://pair?v=9&n=PC&h=10.0.0.2&p=47800&f=$fp&t=$token"))
        assertNull(PairingInvite.parse("msar://pair?v=0&n=%E4%B&h=10.0.0.2&p=47800&f=$fp&t=$token"))
    }

    @Test
    fun `fingerprint is lowercase sha256 hex`() {
        assertEquals(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            PairingCrypto.fingerprint("abc".toByteArray()),
        )
    }
}
