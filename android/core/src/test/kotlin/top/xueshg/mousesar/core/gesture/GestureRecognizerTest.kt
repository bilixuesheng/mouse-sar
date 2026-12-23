package top.xueshg.mousesar.core.gesture

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.KeyDown
import top.xueshg.mousesar.core.protocol.KeyUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.core.protocol.Scroll
import top.xueshg.mousesar.core.protocol.Zoom

class GestureRecognizerTest {
    private val recognizer = GestureRecognizer()

    /** Feeds the touches, then lets some time pass. */
    private fun feed(vararg events: TouchEvent): List<Message> = recognizer.feed(*events)

    private fun GestureRecognizer.feed(vararg events: TouchEvent): List<Message> =
        events.flatMap { onTouch(it) } + onTime(events.last().timeMillis + 1000)

    private val leftClick = listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left))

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
    fun `tap then touch again and slide is one drag, not a double click`() {
        val messages = feed(
            down(0f, 0f, 0), up(0f, 0f, 50),
            down(0f, 0f, 150), move(40f, 0f, 200), move(80f, 0f, 250), up(80f, 0f, 300),
        )

        assertEquals(
            listOf(ButtonDown(MouseButton.Left), RelativeMove(40, 0), RelativeMove(40, 0), ButtonUp(MouseButton.Left)),
            messages,
        )
    }

    @Test
    fun `tap then touch again and keep still holds the button`() {
        val touches = listOf(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 150))
        val before = touches.flatMap(recognizer::onTouch)
        val deadline = recognizer.deadline!!

        assertEquals(emptyList<Message>(), before + recognizer.onTime(deadline - 1))
        assertEquals(listOf(ButtonDown(MouseButton.Left)), recognizer.onTime(deadline))
        assertEquals(listOf(RelativeMove(3, 0)), recognizer.onTouch(move(3f, 0f, 900)))
        assertEquals(listOf(ButtonUp(MouseButton.Left)), recognizer.onTouch(up(3f, 0f, 950)))
    }

    @Test
    fun `a click is sent as soon as no second touch can follow`() {
        val atOnce = listOf(down(0f, 0f, 0), up(0f, 0f, 50)).flatMap(recognizer::onTouch)

        assertEquals(emptyList<Message>(), atOnce)
        assertEquals(leftClick, recognizer.onTime(recognizer.deadline!!))
        assertEquals(null, recognizer.deadline)
    }

    @Test
    fun `with tap dragging off a tap clicks at once and touching again only moves`() {
        val plain = GestureRecognizer(tapDrag = false)
        val atOnce = listOf(down(0f, 0f, 0), up(0f, 0f, 50)).flatMap(plain::onTouch)
        val again = listOf(down(0f, 0f, 100), move(40f, 0f, 150), up(40f, 0f, 200)).flatMap(plain::onTouch)

        assertEquals(leftClick, atOnce)
        assertEquals(listOf(RelativeMove(40, 0)), again)
    }

    @Test
    fun `a tap followed by two fingers is a click and then that gesture`() {
        val messages = feed(
            down(100f, 100f, 0), up(100f, 100f, 50),
            down(100f, 100f, 150, id = 0), down(200f, 100f, 160, id = 1), up(100f, 100f, 220, id = 0), up(200f, 100f, 230, id = 1),
        )

        assertEquals(leftClick + ButtonDown(MouseButton.Right) + ButtonUp(MouseButton.Right), messages)
    }

    @Test
    fun `leaving the page mid drag releases the button`() {
        listOf(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 150), move(40f, 0f, 200)).flatMap(recognizer::onTouch)

        assertEquals(listOf(ButtonUp(MouseButton.Left)), recognizer.cancel())
        assertEquals(leftClick, feed(down(0f, 0f, 1000), up(0f, 0f, 1050)))
    }

    @Test
    fun `the phone vibrates right at the tap although the click waits`() {
        var felt = 0
        val r = GestureRecognizer(onFeel = { felt++ })
        listOf(down(0f, 0f, 0), up(0f, 0f, 50)).flatMap(r::onTouch)

        assertEquals(1, felt)
        r.onTime(1000)
        assertEquals(1, felt)
    }

    @Test
    fun `two quick taps double click`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 150), up(0f, 0f, 200))

        assertEquals(leftClick + leftClick, messages)
    }

    @Test
    fun `an unsteady second tap is still a double click and no drag`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(5f, 5f, 150), move(20f, 15f, 170), up(20f, 15f, 200))

        assertEquals(leftClick + leftClick, messages)
    }

    /** Windows only takes two clicks for a double click when they are at the same place. */
    @Test
    fun `an unsteady second tap does not move the cursor away from where the first one clicked`() {
        for (recognizer in listOf(GestureRecognizer(), GestureRecognizer(tapDrag = false))) {
            val messages = recognizer.feed(down(0f, 0f, 0), up(0f, 0f, 50), down(5f, 5f, 400), move(20f, 15f, 420), up(20f, 15f, 450))

            assertEquals(leftClick + leftClick, messages)
        }
    }

    @Test
    fun `once a touch right after a click is clearly no tap, the cursor makes up for what it waited`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 400), move(20f, 0f, 416), move(40f, 0f, 432), move(50f, 0f, 448), up(50f, 0f, 500))

        assertEquals(leftClick + RelativeMove(40, 0) + RelativeMove(10, 0), messages)
    }

    @Test
    fun `two slower taps still make two clicks`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 320), up(0f, 0f, 380))

        assertEquals(leftClick + leftClick, messages)
    }

    @Test
    fun `touching again after the click was sent just moves the cursor`() {
        val messages = feed(down(0f, 0f, 0), up(0f, 0f, 50), down(0f, 0f, 600), move(40f, 0f, 650), up(40f, 0f, 700))

        assertEquals(leftClick + RelativeMove(40, 0), messages)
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
    // ---- Three and four fingers ----

    /** [count] fingers 100 px apart landing 10 ms apart, then travelling along [path] together, then lifting. */
    private fun fingers(count: Int, vararg path: Pair<Float, Float>, liftAt: Long = 400): List<TouchEvent> = buildList {
        for (id in 0 until count) add(down(100f + id * 100f, 300f, id * 10L, id))
        path.forEachIndexed { step, (dx, dy) ->
            val t = 50L + step * 16
            for (id in 0 until count) add(move(100f + id * 100f + dx, 300f + dy, t, id))
        }
        val (dx, dy) = path.lastOrNull() ?: (0f to 0f)
        for (id in 0 until count) add(up(100f + id * 100f + dx, 300f + dy, liftAt + id, id))
    }

    private fun chord(vararg keys: Int): List<Message> = keys.map { KeyDown(it) } + keys.reversed().map { KeyUp(it) }

    private val swipe = GestureRecognizer(swipeStepPx = 80f)

    @Test
    fun `three finger tap clicks the middle button`() {
        val messages = fingers(3, liftAt = 120).flatMap(recognizer::onTouch)

        assertEquals(listOf(ButtonDown(MouseButton.Middle), ButtonUp(MouseButton.Middle)), messages)
    }

    @Test
    fun `three finger swipe up opens task view once`() {
        val messages = fingers(3, 0f to -50f, 0f to -100f, 0f to -200f).flatMap(swipe::onTouch)

        assertEquals(chord(VK_LWIN, VK_TAB), messages)
    }

    @Test
    fun `three finger swipe down shows the desktop`() {
        val messages = fingers(3, 0f to 60f, 0f to 120f).flatMap(swipe::onTouch)

        assertEquals(chord(VK_LWIN, VK_D), messages)
    }

    @Test
    fun `three finger swipe right holds alt and steps through windows until the fingers lift`() {
        val events = fingers(3, 40f to 0f, 90f to 0f, 170f to 0f, 250f to 0f)
        val beforeLift = events.dropLast(3).flatMap(swipe::onTouch)
        val atLift = events.takeLast(3).flatMap(swipe::onTouch)

        assertEquals(listOf(KeyDown(VK_MENU)) + chord(VK_TAB) + chord(VK_TAB) + chord(VK_TAB), beforeLift)
        assertEquals(listOf(KeyUp(VK_MENU)), atLift)
    }

    @Test
    fun `three finger swipe left steps backwards with shift tab`() {
        val messages = fingers(3, -90f to 0f, -170f to 0f).flatMap(swipe::onTouch)

        assertEquals(
            listOf(KeyDown(VK_MENU)) + chord(VK_SHIFT, VK_TAB) + chord(VK_SHIFT, VK_TAB) + KeyUp(VK_MENU),
            messages,
        )
    }

    @Test
    fun `going back while switching windows moves the selection back`() {
        val messages = fingers(3, 170f to 0f, 90f to 0f).flatMap(swipe::onTouch)

        assertEquals(
            listOf(KeyDown(VK_MENU)) + chord(VK_TAB) + chord(VK_TAB) + chord(VK_SHIFT, VK_TAB) + KeyUp(VK_MENU),
            messages,
        )
    }

    @Test
    fun `small three finger movement neither swipes nor clicks after the tap timeout`() {
        val messages = fingers(3, 30f to 10f, liftAt = 600).flatMap(swipe::onTouch)

        assertEquals(emptyList<Message>(), messages)
    }

    @Test
    fun `four finger swipe left switches to the desktop on the right`() {
        val messages = fingers(4, -50f to 0f, -100f to 0f, -200f to 0f).flatMap(swipe::onTouch)

        assertEquals(chord(VK_CONTROL, VK_LWIN, VK_RIGHT), messages)
    }

    @Test
    fun `four finger swipe right switches to the desktop on the left`() {
        val messages = fingers(4, 100f to 0f).flatMap(swipe::onTouch)

        assertEquals(chord(VK_CONTROL, VK_LWIN, VK_LEFT), messages)
    }

    @Test
    fun `a fourth finger turns a pending three finger touch into a four finger gesture`() {
        val messages = fingers(4, 0f to -100f, 120f to -100f).flatMap(swipe::onTouch)

        assertEquals(emptyList<Message>(), messages)
    }

    // ---- Settings ----

    @Test
    fun `higher sensitivity moves the cursor further`() {
        val fast = GestureRecognizer(sensitivity = 2f)
        val slow = GestureRecognizer(sensitivity = 0.5f)
        val slide = listOf(down(0f, 0f, 0), move(30f, -10f, 16), up(30f, -10f, 32))

        assertEquals(listOf(RelativeMove(60, -20)), slide.flatMap(fast::onTouch))
        assertEquals(listOf(RelativeMove(15, -5)), slide.flatMap(slow::onTouch))
    }

    @Test
    fun `with acceleration slow strokes stay exact and fast strokes go further`() {
        // Held past the tap timeout so neither counts as a tap.
        val slow = listOf(down(0f, 0f, 0), move(10f, 0f, 80), move(20f, 0f, 160), up(20f, 0f, 400)) // 0.125 px/ms
        val fast = listOf(down(0f, 0f, 0), move(40f, 0f, 16), up(40f, 0f, 400))                      // 2.5 px/ms

        assertEquals(listOf(RelativeMove(10, 0), RelativeMove(10, 0)), slow.flatMap(GestureRecognizer(acceleration = 1f)::onTouch))
        assertEquals(listOf(RelativeMove(80, 0)), fast.flatMap(GestureRecognizer(acceleration = 1f)::onTouch))
    }

    @Test
    fun `how often the touchscreen looks makes no difference to how far a stroke goes`() {
        // 240 px in 160 ms, told every 16, 8, 4 or 2 ms.
        val distances = listOf(16, 8, 4, 2).map { step ->
            val stroke = listOf(down(0f, 0f, 0)) + (step..160 step step).map { move(it * 1.5f, 0f, it.toLong()) } + up(240f, 0f, 400)
            stroke.flatMap(GestureRecognizer(acceleration = 1f)::onTouch).filterIsInstance<RelativeMove>().sumOf { it.dx }
        }

        distances.forEach { assertTrue(it in distances[0] - 12..distances[0] + 12, "$distances") }
    }

    @Test
    fun `turning natural scrolling off reverses the scroll direction`() {
        val traditional = GestureRecognizer(scrollUnitsPerPx = 2f, naturalScroll = false)

        assertEquals(Scroll(0, -100), twoFingerSlide(0f, 50f).flatMap(traditional::onTouch).sumOfScroll())
        assertEquals(Scroll(-80, 0), GestureRecognizer(scrollUnitsPerPx = 2f, naturalScroll = false)
            .let { r -> twoFingerSlide(-40f, 0f).flatMap(r::onTouch) }.sumOfScroll())
    }

    private companion object {
        const val VK_TAB = 0x09
        const val VK_SHIFT = 0x10
        const val VK_CONTROL = 0x11
        const val VK_MENU = 0x12
        const val VK_LEFT = 0x25
        const val VK_RIGHT = 0x27
        const val VK_D = 0x44
        const val VK_LWIN = 0x5B
    }
}
