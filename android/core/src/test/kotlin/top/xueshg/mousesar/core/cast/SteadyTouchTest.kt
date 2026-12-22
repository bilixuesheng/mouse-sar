package top.xueshg.mousesar.core.cast

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class SteadyTouchTest {
    /** The picture is 1000 px wide and high in the view, from its corner. */
    private val touch = SteadyTouch(slop = 10f)

    private fun land(x: Float, y: Float, t: Long, id: Long = 1) = touch.land(id, x, y, x / 1000, y / 1000, t)
    private fun move(x: Float, y: Float, id: Long = 1) = touch.move(id, x, y, x / 1000, y / 1000)
    private fun lift(x: Float, y: Float, t: Long, id: Long = 1) = touch.lift(id, x, y, x / 1000, y / 1000, t)

    @Test
    fun `a tap stays where it landed however the finger rolls`() {
        val landed = land(500f, 500f, 0)

        assertEquals(0.5f to 0.5f, landed)
        assertEquals(landed, move(506f, 504f))
        assertEquals(landed, lift(507f, 505f, 80))
    }

    @Test
    fun `the second tap of a double tap lands exactly on the first`() {
        land(500f, 500f, 0)
        lift(503f, 500f, 80)

        assertEquals(0.5f to 0.5f, land(518f, 510f, 200))
        assertEquals(0.5f to 0.5f, lift(520f, 512f, 260))
        assertEquals(0.5f to 0.5f, land(503f, 499f, 400)) // and a third
    }

    @Test
    fun `it lands on the first even when the picture has moved under the finger since`() {
        land(500f, 500f, 0)
        lift(500f, 500f, 80)

        assertEquals(0.5f to 0.5f, touch.land(1, 505f, 500f, 0.8f, 0.2f, 200))
    }

    @Test
    fun `a tap further away, later, or after a drag is its own`() {
        land(500f, 500f, 0)
        lift(500f, 500f, 80)
        assertEquals(0.53f to 0.5f, land(530f, 500f, 200))
        lift(530f, 500f, 260)
        assertEquals(0.531f to 0.5f, land(531f, 500f, 700))
        move(900f, 500f)
        lift(531f, 500f, 760)
        assertEquals(0.533f to 0.5f, land(533f, 500f, 800))
    }

    @Test
    fun `a second finger is no double tap`() {
        land(500f, 500f, 0)
        lift(500f, 500f, 80)
        land(100f, 100f, 150, id = 2)

        assertEquals(0.505f to 0.5f, land(505f, 500f, 200, id = 3))
    }

    @Test
    fun `a drag starts without a jump and soon is right under the finger, also when it comes back`() {
        land(500f, 500f, 0)
        var last = 0.5f
        for (x in 501..560) {
            val (u, _) = move(x.toFloat(), 500f)
            assert(u >= last && u - last < 0.004f) { "$last to $u at $x" }
            last = u
        }

        assertEquals(0.56f, last)
        assertEquals(0.502f to 0.5f, move(502f, 500f))
        assertEquals(0.502f to 0.5f, lift(502f, 500f, 900))
    }
}
