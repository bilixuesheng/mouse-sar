package top.xueshg.mousesar.connection

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import top.xueshg.mousesar.core.pairing.PairingCrypto
import java.math.BigInteger
import java.net.Socket
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.Principal
import java.security.PrivateKey
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.util.Date
import javax.net.ssl.SSLEngine
import javax.net.ssl.X509ExtendedKeyManager
import javax.net.ssl.X509TrustManager
import javax.security.auth.x500.X500Principal

/**
 * This 手机端's long-lived TLS identity: an EC P-256 key in the Android Keystore (it never leaves the phone)
 * with a self-signed certificate. The 电脑端 remembers the certificate's fingerprint when they pair.
 */
object PhoneIdentity {
    private const val ALIAS = "mousesar-identity"
    private const val YEAR_MILLIS = 365L * 24 * 3600 * 1000

    @Volatile
    private var cached: KeyStore.PrivateKeyEntry? = null

    private fun entry(): KeyStore.PrivateKeyEntry = cached ?: synchronized(this) {
        cached ?: run {
            val keyStore = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
            if (!keyStore.containsAlias(ALIAS)) generate()
            (keyStore.getEntry(ALIAS, null) as KeyStore.PrivateKeyEntry).also { cached = it }
        }
    }

    private fun generate() {
        val now = System.currentTimeMillis()
        KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
            initialize(
                KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
                    .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
                    .setDigests(KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_SHA384, KeyProperties.DIGEST_NONE)
                    .setCertificateSubject(X500Principal("CN=Mouse SAR Phone"))
                    .setCertificateSerialNumber(BigInteger.valueOf(now))
                    .setCertificateNotBefore(Date(now - YEAR_MILLIS / 365))
                    .setCertificateNotAfter(Date(now + 30 * YEAR_MILLIS))
                    .build(),
            )
        }.generateKeyPair()
    }

    /** SHA-256 of this phone's certificate (lowercase hex). Blocking the first time: call off the main thread. */
    val fingerprint: String get() = PairingCrypto.fingerprint(entry().certificate.encoded)

    /**
     * Always offers this identity as the client certificate. The default key manager would drop it when the
     * 电脑端 (Windows SChannel) lists acceptable issuers, since a self-signed certificate matches none of them.
     */
    fun keyManager(): X509ExtendedKeyManager = object : X509ExtendedKeyManager() {
        override fun chooseClientAlias(keyType: Array<out String>?, issuers: Array<out Principal>?, socket: Socket?) = ALIAS
        override fun chooseEngineClientAlias(keyType: Array<out String>?, issuers: Array<out Principal>?, engine: SSLEngine?) = ALIAS
        override fun getClientAliases(keyType: String?, issuers: Array<out Principal>?) = arrayOf(ALIAS)
        override fun getCertificateChain(alias: String?): Array<X509Certificate> = arrayOf(entry().certificate as X509Certificate)
        override fun getPrivateKey(alias: String?): PrivateKey = entry().privateKey
        override fun chooseServerAlias(keyType: String?, issuers: Array<out Principal>?, socket: Socket?): String? = null
        override fun getServerAliases(keyType: String?, issuers: Array<out Principal>?): Array<String>? = null
    }
}

/**
 * Trusts the 电脑端 by certificate fingerprint: the one remembered at pairing, or, while pairing by PIN, whatever
 * it presents (the pairing proof is bound to it, so the 电脑端 rejects a proof made through a man in the middle).
 */
internal class PcTrustManager(private val expectedFingerprint: String?) : X509TrustManager {
    /** Fingerprint of the certificate the 电脑端 presented, once the handshake got that far. */
    @Volatile
    var seenFingerprint: String? = null
        private set

    override fun checkServerTrusted(chain: Array<out X509Certificate>, authType: String?) {
        val fingerprint = PairingCrypto.fingerprint(chain.first().encoded)
        seenFingerprint = fingerprint
        if (expectedFingerprint != null && fingerprint != expectedFingerprint) {
            throw CertificateException("电脑端证书与配对时不一致")
        }
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) =
        throw CertificateException("Not a server")

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
}
