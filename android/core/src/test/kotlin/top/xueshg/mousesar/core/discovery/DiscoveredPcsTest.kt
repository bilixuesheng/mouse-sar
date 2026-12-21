package top.xueshg.mousesar.core.discovery

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.Announce

class DiscoveredPcsTest {
    private val fp1 = "11".repeat(32)
    private val fp2 = "22".repeat(32)
    private val pcs = DiscoveredPcs(timeoutMillis = 5_000)

    @Test
    fun `announcements list each pc once by fingerprint, with its latest address`() {
        assertTrue(pcs.heard(Announce(47800, fp1, "书房"), "192.168.1.5", 0))
        assertTrue(pcs.heard(Announce(47800, fp2, "客厅"), "192.168.1.6", 100))
        assertFalse(pcs.heard(Announce(47800, fp1, "书房"), "192.168.1.5", 2_000))
        assertTrue(pcs.heard(Announce(47800, fp1, "书房"), "192.168.1.9", 4_000))

        assertEquals(
            listOf(DiscoveredPc("192.168.1.9", 47800, fp1, "书房"), DiscoveredPc("192.168.1.6", 47800, fp2, "客厅")),
            pcs.current(),
        )
    }

    @Test
    fun `a pc that stops announcing disappears`() {
        pcs.heard(Announce(47800, fp1, "书房"), "192.168.1.5", 0)
        pcs.heard(Announce(47800, fp2, "客厅"), "192.168.1.6", 3_000)

        assertTrue(pcs.expire(6_000))
        assertEquals(listOf("客厅"), pcs.current().map { it.pcName })
        assertFalse(pcs.expire(7_000))
    }
}
