package top.xueshg.mousesar.core.discovery

import top.xueshg.mousesar.core.protocol.Announce

/** A 电脑端 heard on the LAN: its [Announce] plus the address the datagram came from. */
data class DiscoveredPc(val host: String, val port: Int, val fingerprint: String, val pcName: String)

/**
 * The 电脑端 currently announcing themselves, keyed by certificate fingerprint. One that has not been heard for
 * [timeoutMillis] is gone (the 电脑端 broadcasts every two seconds).
 */
class DiscoveredPcs(private val timeoutMillis: Long = 7_000) {
    private val seen = LinkedHashMap<String, Pair<DiscoveredPc, Long>>()

    /** Records an announcement; returns true when the visible list changed. */
    fun heard(announce: Announce, host: String, nowMillis: Long): Boolean {
        val pc = DiscoveredPc(host, announce.port, announce.fingerprint, announce.pcName)
        val changed = seen[pc.fingerprint]?.first != pc
        seen[pc.fingerprint] = pc to nowMillis
        return expire(nowMillis) || changed
    }

    /** Drops 电脑端 not heard for a while; returns true when the visible list changed. */
    fun expire(nowMillis: Long): Boolean = seen.entries.removeAll { nowMillis - it.value.second > timeoutMillis }

    fun current(): List<DiscoveredPc> = seen.values.map { it.first }
}
