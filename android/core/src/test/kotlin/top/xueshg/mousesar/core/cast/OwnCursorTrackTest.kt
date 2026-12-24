package top.xueshg.mousesar.core.cast

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.OwnCursor
import kotlin.math.hypot
import kotlin.math.roundToInt

class OwnCursorTrackTest {
    private val moves = MoveLog()
    private val track = OwnCursorTrack(moves)

    private fun move(dx: Int, dy: Int) {
        moves.asked(dx, dy)
        moves.sent(dx, dy)
    }

    private fun report(x: Int, y: Int, moves: Int) = track.report(OwnCursor(x, y, 1000, 500, moves, 0))

    private fun at(seconds: Float = 0f): Pair<Float, Float> {
        track.step(seconds)
        return track.x to track.y
    }

    @Test
    fun `moves show at once, before they are sent and before the PC has them`() {
        report(100, 100, moves = 0)

        moves.asked(5, 0)
        assertEquals(105f to 100f, at())
        moves.asked(1, 2)
        moves.sent(6, 2) // merged
        moves.asked(10, 0)

        assertEquals(116f to 102f, at())
    }

    @Test
    fun `a report does not count its moves twice, so the cursor does not jump`() {
        report(100, 100, moves = 0)
        repeat(4) { move(10, 0) }
        assertEquals(140f to 100f, at())

        report(120, 100, moves = 2)

        assertEquals(140f to 100f, track.x to track.y)
        assertTrue(!track.gliding)
        report(140, 100, moves = 4)
        assertEquals(140f to 100f, at())
    }

    @Test
    fun `it stops at each edge as the PC lets it`() {
        report(10, 10, moves = 0)

        move(-50, 0)
        move(30, 0)

        assertEquals(30f to 10f, at())
        move(5000, 5000)
        assertEquals(999f to 499f, at())
    }

    @Test
    fun `a cursor that is elsewhere than expected glides over`() {
        report(100, 100, moves = 0)

        report(500, 100, moves = 0) // a touch

        assertEquals(100f, track.x, 0f)
        assertTrue(at(0.07f).first in 340f..360f) // most of the way
        assertEquals(500f to 100f, at(1f))
        assertTrue(!track.gliding)
    }

    @Test
    fun `it stays under a finger, whatever the PC says meanwhile`() {
        report(100, 100, moves = 0)

        track.touch(0.5f to 0.5f)
        assertEquals(500f to 250f, at(1f))
        report(490, 250, moves = 0) // how far the PC got
        track.touch(0.8f to 0.5f)
        assertEquals(800f to 250f, at())

        track.touch(null)
        report(700, 250, moves = 0)
        assertEquals(800f to 250f, at(0.05f)) // the last of it is still on its way
        report(800, 250, moves = 0)
        assertEquals(800f to 250f, at(1f))
        assertTrue(!track.gliding)
    }

    @Test
    fun `after a finger it goes where the PC has put it after all`() {
        report(100, 100, moves = 0)

        track.touch(0.5f to 0.5f)
        at(1f)
        track.touch(null)
        assertTrue(track.gliding) // not at rest before that is known
        at(0.3f)

        assertEquals(100f to 100f, at(1f))
        assertTrue(!track.gliding)
    }

    @Test
    fun `the count starts again after 65536`() {
        repeat(65_536 + 3) { move(1, 0) }

        report(100, 100, moves = 1) // that is 65537

        assertEquals(102f to 100f, at())
    }

    @Test
    fun `the system's cursor goes as far as Windows lets it, which it learns`() {
        for (speed in listOf(0.5f, 1f, 1.75f, 3f)) {
            val moves = MoveLog()
            val track = OwnCursorTrack(moves, ofTheSystem = true)
            fun move(dx: Int, dy: Int) {
                moves.asked(dx, dy)
                moves.sent(dx, dy)
            }
            var worst = 0f
            for (i in 0..100) {
                if (i > 0) move(6, 2)
                val toX = 100 + 6 * i * speed
                val toY = 100 + 2 * i * speed
                track.step(0.008f)
                if (i > 60) worst = maxOf(worst, hypot(track.x - toX, track.y - toY))
                if (i % 4 == 0) track.report(OwnCursor(toX.roundToInt(), toY.roundToInt(), 1920, 1080, i, 0))
            }
            assertTrue(worst < 1.5f, "$speed: $worst")
        }
    }

    @Test
    fun `somebody else's hand on the mouse, an edge and little moves say nothing about the speed`() {
        val track = OwnCursorTrack(moves, ofTheSystem = true)
        fun report(x: Int, y: Int, moves: Int) = track.report(OwnCursor(x, y, 1000, 500, moves, 0))
        report(100, 100, 0)

        move(20, 0)
        report(110, 300, 1) // elsewhere
        move(-500, 0)
        report(0, 300, 2) // the edge
        move(1, 0)
        report(3, 300, 3)
        track.step(1f)
        move(100, 0)

        track.step(0f)
        assertEquals(103f, track.x, 0.01f)
    }

    @Test
    fun `nothing to draw, and then it appears without gliding`() {
        report(100, 100, moves = 0)

        track.report(OwnCursor(0, 0, 1000, 500, 0, OwnCursor.NOTHING_TO_DRAW))
        assertNull(track.last)
        report(700, 100, moves = 0)

        assertEquals(700f to 100f, at())
    }
}
