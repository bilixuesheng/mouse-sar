package top.xueshg.mousesar.core.keyboard

import top.xueshg.mousesar.core.protocol.KeyDown
import top.xueshg.mousesar.core.protocol.KeyUp
import top.xueshg.mousesar.core.protocol.Message

/** How a modifier key button currently applies to the next key. */
enum class ModifierState {
    Off,

    /** Finger is on the button: applies to every key until lifted. */
    Held,

    /** Tapped once: applies to the next key only. */
    OneShot,

    /** Tapped twice: applies to every key until tapped again. */
    Locked,
}

/**
 * Turns presses and releases of 键盘模式 key buttons into protocol messages. Keys are Windows virtual-key codes.
 * Modifiers are sent to the 电脑端 lazily, right before the first ordinary key they apply to.
 */
class KeyboardTranslator {
    private class Modifier {
        var fingerDown = false
        var usedWhileHeld = false
        var latch = ModifierState.Off
        var downOnPc = false
        val active get() = fingerDown || latch != ModifierState.Off
    }

    private val modifiers = MODIFIERS.associateWith { Modifier() }

    fun modifierState(key: Int): ModifierState =
        modifiers.getValue(key).let { if (it.fingerDown) ModifierState.Held else it.latch }

    fun press(key: Int): List<Message> {
        modifiers[key]?.let {
            it.fingerDown = true
            it.usedWhileHeld = false
            return emptyList()
        }
        val messages = mutableListOf<Message>()
        for ((code, modifier) in modifiers) {
            if (!modifier.active) continue
            if (modifier.fingerDown) modifier.usedWhileHeld = true
            if (!modifier.downOnPc) {
                modifier.downOnPc = true
                messages += KeyDown(code)
            }
        }
        return messages + KeyDown(key)
    }

    fun release(key: Int): List<Message> {
        val modifier = modifiers[key]
        if (modifier == null) {
            val messages = mutableListOf<Message>(KeyUp(key))
            for ((code, m) in modifiers.entries.reversed()) {
                if (m.latch == ModifierState.OneShot && !m.fingerDown) {
                    m.latch = ModifierState.Off
                    messages += liftOnPc(code, m)
                }
            }
            return messages
        }
        modifier.fingerDown = false
        modifier.latch = when {
            modifier.usedWhileHeld -> ModifierState.Off
            modifier.latch == ModifierState.Off -> ModifierState.OneShot
            modifier.latch == ModifierState.OneShot -> ModifierState.Locked
            else -> ModifierState.Off
        }
        return if (modifier.active) emptyList() else liftOnPc(key, modifier)
    }

    /** Clears every modifier, e.g. when 键盘模式 is left; returns the releases for modifiers down on the 电脑端. */
    fun reset(): List<Message> = modifiers.entries.reversed().flatMap { (code, modifier) ->
        modifier.fingerDown = false
        modifier.latch = ModifierState.Off
        liftOnPc(code, modifier)
    }

    private fun liftOnPc(code: Int, modifier: Modifier): List<Message> {
        if (!modifier.downOnPc) return emptyList()
        modifier.downOnPc = false
        return listOf(KeyUp(code))
    }

    companion object {
        /** Ctrl, Shift, Alt, Win: the order they go down on the 电脑端. */
        val MODIFIERS = listOf(0x11, 0x10, 0x12, 0x5B)
    }
}
