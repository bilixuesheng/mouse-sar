package top.xueshg.mousesar.core.gesture

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.RelativeMove

class GestureRecognizerTest {
    private val recognizer = GestureRecognizer()

    private fun feed(vararg events: TouchEvent): List<Message> = events.flatMap { recognizer.onTouch(it) }

    private fun down(x: Float, y: Float, t: Long) = TouchEvent(0, TouchAction.Down, x, y, t)
    private fun move(x: Float, y: Float, t: Long) = TouchEvent(0, TouchAction.Move, x, y, t)
    private fun up(x: Float, y: Float, t: Long) = TouchEvent(0, TouchAction.Up, x, y, t)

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
    fun `sub-pixel movement accumulates instead of being lost`() {
        val messages = feed(down(0f, 0f, 0), move(0.6f, 0f, 16), move(1.2f, 0f, 32), move(1.8f, 0f, 48))

        assertEquals(listOf(RelativeMove(1, 0)), messages)
    }
}
