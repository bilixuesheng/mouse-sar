package top.xueshg.mousesar.core.pairing

import java.security.MessageDigest
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/** Certificate fingerprints and 配对证明. Algorithms and test vectors: protocol/pairing-samples.txt. */
object PairingCrypto {
    private val PROOF_LABEL = "MSAR-PAIR".toByteArray(Charsets.US_ASCII)

    /** SHA-256 of a certificate's DER encoding, as lowercase hex. */
    fun fingerprint(certificateDer: ByteArray): String = MessageDigest.getInstance("SHA-256").digest(certificateDer).toHex()

    /**
     * HMAC-SHA256 keyed with the pairing secret over "MSAR-PAIR" + the 手机端 and 电脑端 certificate fingerprints.
     * The 电脑端 checks it against the certificates it actually sees, so a man in the middle cannot reuse it.
     */
    fun proof(secret: ByteArray, clientFingerprint: String, serverFingerprint: String): String {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(secret, "HmacSHA256"))
        mac.update(PROOF_LABEL)
        mac.update(clientFingerprint.hexToBytes())
        mac.update(serverFingerprint.hexToBytes())
        return mac.doFinal().toHex()
    }

    fun pinSecret(pin: String): ByteArray = pin.toByteArray(Charsets.US_ASCII)
}
