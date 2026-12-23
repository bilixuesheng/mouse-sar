package top.xueshg.mousesar.cast

import org.junit.Assert.assertEquals
import org.junit.Test

class CastMeterTest {
    private var millis = 0L
    private val meter = CastMeter { millis * 1_000_000 }

    @Test
    fun `reads what came since the reading before`() {
        repeat(30) { i ->
            meter.arrived(i * 1000L, 12_500)
            millis += 8
            if (i != 7) meter.shown(i * 1000L) // that one the decoder left out
            millis += 8
        }
        millis = 500

        assertEquals("每秒 58 张 · 6.0 Mbps · 解码 8 ms · 往返 4 ms", castReadout(meter.read(), 4.2f))
        millis += 1000
        assertEquals("每秒 0 张 · 0.0 Mbps", castReadout(meter.read(), null))
    }
}
