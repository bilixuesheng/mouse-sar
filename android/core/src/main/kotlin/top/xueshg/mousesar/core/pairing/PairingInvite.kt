package top.xueshg.mousesar.core.pairing

import java.io.ByteArrayOutputStream

/**
 * The content of the 电脑端 pairing QR code: where the 电脑端 is, which certificate it must present, and the
 * one-time token that proves the 手机端 saw the screen. Format: protocol/pairing-samples.txt.
 */
data class PairingInvite(
    val pcName: String,
    val hosts: List<String>,
    val port: Int,
    val fingerprint: String,
    val token: String,
) {
    fun format(): String =
        "msar://pair?v=0&n=${encode(pcName)}&h=${hosts.joinToString(",") { encode(it) }}&p=$port&f=$fingerprint&t=$token"

    companion object {
        private val HEX_64 = Regex("^[0-9a-f]{64}$")
        private val HEX_TOKEN = Regex("^[0-9a-f]{32,128}$")

        /** Parses a scanned QR code; null if it is not a Mouse SAR pairing code. */
        fun parse(text: String): PairingInvite? {
            val prefix = "msar://pair?"
            if (!text.startsWith(prefix)) return null
            val params = text.removePrefix(prefix).split('&').mapNotNull {
                val i = it.indexOf('=')
                if (i < 0) null else it.substring(0, i) to it.substring(i + 1)
            }.toMap()
            return try {
                val port = params["p"]?.toInt() ?: return null
                val fingerprint = params["f"]?.lowercase() ?: return null
                val token = params["t"]?.lowercase() ?: return null
                val hosts = params["h"]?.split(',')?.map(::decode)?.filter { it.isNotBlank() } ?: return null
                if (params["v"] != "0" || port !in 1..65535 || hosts.isEmpty()) return null
                if (!HEX_64.matches(fingerprint) || !HEX_TOKEN.matches(token)) return null
                PairingInvite(decode(params["n"] ?: ""), hosts, port, fingerprint, token)
            } catch (e: IllegalArgumentException) {
                null
            }
        }

        private fun encode(text: String): String = buildString {
            for (b in text.toByteArray(Charsets.UTF_8)) {
                val c = (b.toInt() and 0xFF).toChar()
                if (c in 'A'..'Z' || c in 'a'..'z' || c in '0'..'9' || c in "-_.~") append(c) else append("%%%02X".format(b.toInt() and 0xFF))
            }
        }

        private fun decode(text: String): String {
            val out = ByteArrayOutputStream()
            var i = 0
            while (i < text.length) {
                if (text[i] == '%') {
                    require(i + 3 <= text.length) { "Bad escape" }
                    out.write(text.substring(i + 1, i + 3).toInt(16))
                    i += 3
                } else {
                    out.write(text[i].toString().toByteArray(Charsets.UTF_8))
                    i++
                }
            }
            return out.toString(Charsets.UTF_8.name())
        }
    }
}
