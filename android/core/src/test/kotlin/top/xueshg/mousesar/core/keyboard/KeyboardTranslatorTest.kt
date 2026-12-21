package top.xueshg.mousesar.core.keyboard

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test
import top.xueshg.mousesar.core.protocol.KeyDown
import top.xueshg.mousesar.core.protocol.KeyUp
import top.xueshg.mousesar.core.protocol.Message

class KeyboardTranslatorTest {
    private val keyboard = KeyboardTranslator()

    // Windows virtual-key codes written as literals, independent of the production constants.
    private val ctrl = 0x11
    private val c = 0x43
    private val alt = 0x12
    private val tab = 0x09
    private val win = 0x5B
    private val d = 0x44
    private val v = 0x56
    private val shift = 0x10
    private val esc = 0x1B

    private fun tap(key: Int): List<Message> = keyboard.press(key) + keyboard.release(key)

    @Test
    fun `tapping a key presses and releases it`() {
        assertEquals(listOf(KeyDown(c), KeyUp(c)), tap(c))
    }

    @Test
    fun `holding Ctrl while tapping C sends Ctrl+C and releases Ctrl when the finger lifts`() {
        val messages = keyboard.press(ctrl) + tap(c) + keyboard.release(ctrl)

        assertEquals(listOf(KeyDown(ctrl), KeyDown(c), KeyUp(c), KeyUp(ctrl)), messages)
        assertEquals(ModifierState.Off, keyboard.modifierState(ctrl))
    }

    @Test
    fun `modifier shows as held while the finger is on it`() {
        keyboard.press(ctrl)

        assertEquals(ModifierState.Held, keyboard.modifierState(ctrl))
    }

    @Test
    fun `holding Alt across two Tab taps keeps Alt down for window switching`() {
        val messages = keyboard.press(alt) + tap(tab) + tap(tab) + keyboard.release(alt)

        assertEquals(listOf(KeyDown(alt), KeyDown(tab), KeyUp(tab), KeyDown(tab), KeyUp(tab), KeyUp(alt)), messages)
    }

    @Test
    fun `tapping a modifier alone sends nothing and arms it for the next key only`() {
        assertEquals(emptyList<Message>(), tap(win))
        assertEquals(ModifierState.OneShot, keyboard.modifierState(win))

        assertEquals(listOf(KeyDown(win), KeyDown(d), KeyUp(d), KeyUp(win)), tap(d))
        assertEquals(ModifierState.Off, keyboard.modifierState(win))
        assertEquals(listOf(KeyDown(d), KeyUp(d)), tap(d))
    }

    @Test
    fun `tapping a modifier twice locks it until it is tapped again`() {
        tap(ctrl)
        tap(ctrl)
        assertEquals(ModifierState.Locked, keyboard.modifierState(ctrl))

        val messages = tap(c) + tap(v)
        assertEquals(listOf(KeyDown(ctrl), KeyDown(c), KeyUp(c), KeyDown(v), KeyUp(v)), messages)
        assertEquals(ModifierState.Locked, keyboard.modifierState(ctrl))

        assertEquals(listOf(KeyUp(ctrl)), tap(ctrl))
        assertEquals(ModifierState.Off, keyboard.modifierState(ctrl))
    }

    @Test
    fun `tapping Ctrl and Shift then Esc sends Ctrl+Shift+Esc and releases both`() {
        val messages = tap(ctrl) + tap(shift) + tap(esc)

        assertEquals(
            listOf(KeyDown(ctrl), KeyDown(shift), KeyDown(esc), KeyUp(esc), KeyUp(shift), KeyUp(ctrl)),
            messages,
        )
    }

    @Test
    fun `reset lifts modifiers still down on the PC and clears every modifier`() {
        tap(ctrl)
        tap(ctrl)
        tap(c)
        tap(shift)

        assertEquals(listOf(KeyUp(ctrl)), keyboard.reset())
        assertEquals(ModifierState.Off, keyboard.modifierState(ctrl))
        assertEquals(ModifierState.Off, keyboard.modifierState(shift))
        assertEquals(listOf(KeyDown(c), KeyUp(c)), tap(c))
    }
}
