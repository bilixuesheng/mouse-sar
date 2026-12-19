package top.xueshg.mousesar.core.gesture

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.core.protocol.Scroll
import top.xueshg.mousesar.core.protocol.Zoom

class GestureRecognizerTest {
    private val recognizer = GestureRecognizer()

    private fun feed(vararg events: TouchEvent): List<Message> = events.flatMap { recognizer.onTouch(it) }

    /** Two fingers 100 px apart, both sliding by ([dx], [dy]) in [steps] equal steps, then lifting. */
    private fun twoFingerSlide(dx: Float, dy: Float, steps: Int = 5): List<TouchEvent> = buildList {
        add(down(100f, 100f, 0, id = 0)); add(down(200f, 100f, 10, id = 1))
        for (i in 1..steps) {
            val t = 10L + i * 16
            add(move(100f + dx * i / steps, 100f + dy * i / steps, t, id = 0))
            add(move(200f + dx * i / steps, 100f + dy * i / steps, t, id = 1))
        }
        add(up(100f + dx, 100f + dy, 200, id = 0)); add(up(200f + dx, 100f + dy, 210, id = 1))
    }

    /** Two fingers on a horizontal line around x = 300 moving from [startGap] to [endGap] px apart. */
    private fun pinch(startGap: Float, endGap: Float, steps: Int = 5): List<TouchEvent> = buildList {
        add(down(300f - startGap / 2, 100f, 0, id = 0)); add(down(300f + startGap / 2, 100f, 10, id = 1))
        for (i in 1..steps) {
            val gap = startGap + (endGap - startGap) * i / steps
            val t = 10L + i * 16
            add(move(300f - gap / 2, 100f, t, id = 0)); add(move(300f + gap / 2, 100f, t, id = 1))
        }
        add(up(300f - endGap / 2, 100f, 200, id = 0)); add(up(300f + endGap / 2, 100f, 210, id = 1))
    }

    private fun List<Message>.sumOfZoom(): Zoom {
        assertEquals(emptyList<Message>(), filter { it !is Zoom }, "only zoom messages expected")
        return Zoom(filterIsInstance<Zoom>().sumOf { it.delta })
    }

    private fun List<Message>.sumOfScroll(): Scroll {
        assertEquals(emptyList<Message>(), filter { it !is Scroll }, "only scroll messages expected")
        return filterIsInstance<Scroll>().fold(Scroll(0, 0)) { acc, s -> Scroll(acc.dx + s.dx, acc.dy + s.dy) }
    }

    private fun down(x: Float, y: Float, t: Long, id: Int = 0) = TouchEvent(id, TouchAction.Down, x, y, t)
    private fun move(x: Float, y: Float, t: Long, id: Int = 0) = TouchEvent(id, TouchAction.Move, x, y, t)
    private fun up(x: Float, y: Float, t: Long, id: Int = 0) = TouchEvent(id, TouchAction.Up, x, y, t)

    @Test
    fun `one finger slide moves the cursor and does not click`() {
        val messages = feed(down(0f, 0f, 0), move(30f, 5f, 16), move(50f, 5f, 32), up(50f, 5f, 48))

        assertEquals(listOf(RelativeMove(30, 5), RelativeMove(20, 0)), messages)
    }

    @Test
    fun `one finger tap clicks the left button`() {
        val messages = feed(down(100f, 100f, 0), up(100f, 100f, 80))

        assertEquals(listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left)), messages)
    }

    @Test
    fun `holding a finger still past the tap timeout does not click`() {
        val messages = feed(down(100f, 100f, 0), up(100f, 100f, 1000))

        assertEquals(emptyList<Message>(), messages)
    }

    @Test
    fun `a touch that stays within the tap slop still clicks`() {
        val messages = feed(down(100f, 100f, 0), move(120f, 110f, 40), up(120f, 110f, 80))

        assertEquals(
            listOf(RelativeMove(20, 10), ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left)),
            messages,
        )
    }

    @Test
    fun `a short drag just beyond the tap slop moves without clicking`() {
        val messages = feed(down(100f, 100f, 0), move(125f, 100f, 40), up(125f, 100f, 80))

        assertEquals(listOf(RelativeMove(25, 0)), messages)
    }

    @Test
    fun `tap then touch again and slide drags with the left button held`() {
        val messages = feed(
            down(0f, 0f, 0), up(0f, 0f, 50),
            down(0f, 0f, 150), move(40f, 0f, 200), move(80f, 0f, 250), up(80f, 0f, 300),
        )

        assertEquals(
            listOf(
                ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left),
                ButtonDown(MouseButton.Left), RelativeMove(40, 0), RelativeMove(40, 0), ButtonUp(MouseButton.Left),
            ),
            messages,
        )
    }

    @Test
    fun `two quick taps double click`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 150), up(0f, 0f, 200))

        assertEquals(List(2) { listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left)) }.flatten(), messages)
    }

    @Test
    fun `touching again after the double tap timeout just moves the cursor`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 600), move(40f, 0f, 650), up(40f, 0f, 700))

        assertEquals(listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left), RelativeMove(40, 0)), messages)
    }

    @Test
    fun `sliding after a held, unmoved touch does not start a drag`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 1000), down(0f, 0f, 1100), move(40f, 0f, 1150), up(40f, 0f, 1200))

        assertEquals(listOf(RelativeMove(40, 0)), messages)
    }

    @Test
    fun `two finger tap clicks the right button`() {
        val messages = feed(
            down(100f, 100f, 0, id = 0), down(200f, 100f, 20, id = 1),
            up(100f, 100f, 100, id = 0), up(200f, 100f, 110, id = 1),
        )

        assertEquals(listOf(ButtonDown(MouseButton.Right), ButtonUp(MouseButton.Right)), messages)
    }

    @Test
    fun `two finger touch held past the tap timeout does not click`() {
        val messages = feed(
            down(100f, 100f, 0, id = 0), down(200f, 100f, 20, id = 1),
            up(100f, 100f, 900, id = 0), up(200f, 100f, 910, id = 1),
        )

        assertEquals(emptyList<Message>(), messages)
    }

    @Test
    fun `the finger left after a two finger touch does not move the cursor`() {
        val messages = feed(
            down(100f, 100f, 0, id = 0), down(200f, 100f, 20, id = 1),
            up(100f, 100f, 100, id = 0), move(260f, 100f, 150, id = 1), up(260f, 100f, 200, id = 1),
        )

        assertEquals(emptyList<Message>(), messages)
    }

    @Test
    fun `two finger slide down scrolls up so the content follows the fingers`() {
        val messages = GestureRecognizer(scrollUnitsPerPx = 2f).let { r -> twoFingerSlide(0f, 50f).flatMap(r::onTouch) }

        assertEquals(Scroll(0, 100), messages.sumOfScroll())
    }

    @Test
    fun `two finger slide left scrolls right`() {
        val messages = GestureRecognizer(scrollUnitsPerPx = 2f).let { r -> twoFingerSlide(-40f, 0f).flatMap(r::onTouch) }

        assertEquals(Scroll(80, 0), messages.sumOfScroll())
    }

    @Test
    fun `spreading two fingers zooms in by whole wheel notches`() {
        val messages = GestureRecognizer(zoomStepPx = 50f).let { r -> pinch(100f, 230f).flatMap(r::onTouch) }

        assertEquals(Zoom(240), messages.sumOfZoom())
    }

    @Test
    fun `pinching two fingers together zooms out`() {
        val messages = GestureRecognizer(zoomStepPx = 50f).let { r -> pinch(300f, 150f).flatMap(r::onTouch) }

        assertEquals(Zoom(-360), messages.sumOfZoom())
    }

    @Test
    fun `a slight quick pinch is neither a right click nor a zoom notch`() {
        val messages = GestureRecognizer(zoomStepPx = 60f).let { r -> pinch(100f, 130f).flatMap(r::onTouch) }

        assertEquals(emptyList<Message>(), messages)
    }

    @Test
    fun `sub-pixel movement accumulates instead of being lost`() {
        val messages = feed(down(0f, 0f, 0), move(0.6f, 0f, 16), move(1.2f, 0f, 32), move(1.8f, 0f, 48))

        assertEquals(listOf(RelativeMove(1, 0)), messages)
    }
}
