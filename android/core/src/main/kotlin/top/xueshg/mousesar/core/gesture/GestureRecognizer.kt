package top.xueshg.mousesar.core.gesture

import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.KeyDown
import top.xueshg.mousesar.core.protocol.KeyUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.core.protocol.Scroll
import top.xueshg.mousesar.core.protocol.Zoom
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max

enum class TouchAction { Down, Move, Up }

/** One touch sample in touch-area pixels; [timeMillis] is any monotonic clock. */
data class TouchEvent(val pointerId: Int, val action: TouchAction, val x: Float, val y: Float, val timeMillis: Long)

/**
 * 手势识别器: turns the 触控板 touch event sequence into protocol messages.
 * Pure Kotlin, no Android framework classes.
 *
 * A contact runs from the first finger down to the last finger up. One finger moves the cursor and taps
 * left-click; touching again within [doubleTapTimeoutMillis] of a tap holds the left button until that
 * finger lifts (drag, or a double click when it is a tap too). Two fingers tap right-click and slide to
 * scroll; with [naturalScroll] the content follows the fingers, like a Windows precision touchpad by default.
 * Two fingers spreading or pinching zoom (Ctrl + wheel) in whole wheel notches.
 *
 * Three fingers: tap is a middle click; swiping up opens Task View (Win+Tab), down shows the desktop (Win+D);
 * swiping left or right holds Alt and steps through windows with Tab / Shift+Tab, one step every
 * [swipeStepPx], for as long as the fingers stay down; lifting a finger releases Alt and picks the window.
 * Four fingers swiping left or right switch virtual desktop (Ctrl+Win+Right / Left); the desktops follow the
 * fingers, so swiping left brings in the desktop on the right.
 *
 * @param tapSlop max finger travel (px) for a touch to still count as a tap.
 * @param tapTimeoutMillis max contact duration for a tap.
 * @param doubleTapTimeoutMillis max gap between a tap's lift and the next touch for that touch to drag.
 * @param scrollUnitsPerPx wheel units (120 = one notch) per pixel of two-finger travel.
 * @param zoomStepPx change in finger distance (px) for one zoom notch.
 * @param swipeStepPx three/four-finger travel (px) that commits a swipe, and between two window switches.
 * @param sensitivity 光标灵敏度: cursor travel per finger travel.
 * @param naturalScroll 自然滚动: the content follows the fingers; off, two fingers moving down scroll down.
 * @param acceleration pointer acceleration: slow strokes move the cursor at [sensitivity], fast ones up to
 *   (1 + acceleration) times that, for precise aiming and quick crossing alike. 0 turns it off.
 */
class GestureRecognizer(
    private val tapSlop: Float = 24f,
    private val tapTimeoutMillis: Long = 250,
    private val doubleTapTimeoutMillis: Long = 300,
    private val scrollUnitsPerPx: Float = 1.5f,
    private val zoomStepPx: Float = 60f,
    private val swipeStepPx: Float = 80f,
    private val sensitivity: Float = 1f,
    private val naturalScroll: Boolean = true,
    private val acceleration: Float = 0f,
) {
    private class Finger(val downX: Float, val downY: Float, var x: Float, var y: Float, var time: Long)

    private enum class Mode {
        /** One finger moving the cursor. */
        Cursor,

        /** One finger moving the cursor with the left button held; extra fingers are ignored. */
        Drag,

        /** Exactly two fingers down, not yet travelled far enough to tell what they do. */
        TwoFinger,

        /** Two fingers scrolling. */
        Scroll,

        /** Two fingers zooming. */
        Zoom,

        /** Exactly three fingers down, not yet travelled far enough to tell the swipe direction. */
        ThreeFinger,

        /** Three fingers swiping sideways with Alt held on the 电脑端; extra fingers are ignored. */
        SwitchWindow,

        /** Exactly four fingers down, not yet travelled far enough to tell the swipe direction. */
        FourFinger,

        /** Nothing more to recognize until every finger lifts. */
        Done,
    }

    private val fingers = LinkedHashMap<Int, Finger>()
    private var mode = Mode.Cursor
    private var contactStart = 0L
    private var maxFingers = 0
    /** Set once the contact can no longer be a tap: a finger travelled beyond the slop, or it scrolled or zoomed. */
    private var tapCancelled = false
    private var lastTapUpTime: Long? = null
    private var remainderX = 0f
    private var remainderY = 0f
    private var lastCentroidX = 0f
    private var lastCentroidY = 0f
    private var startDistance = 0f
    private var zoomNotchesSent = 0
    private var originX = 0f
    private var originY = 0f
    private var windowSteps = 0

    fun onTouch(event: TouchEvent): List<Message> {
        if (event.action == TouchAction.Down) return down(event)
        val finger = fingers[event.pointerId] ?: return emptyList()
        val moved = move(finger, event)
        return if (event.action == TouchAction.Up) moved + up(event) else moved
    }

    private fun down(event: TouchEvent): List<Message> {
        val finger = Finger(event.x, event.y, event.x, event.y, event.timeMillis)
        if (fingers.isEmpty()) {
            fingers[event.pointerId] = finger
            contactStart = event.timeMillis
            maxFingers = 1
            tapCancelled = false
            remainderX = 0f; remainderY = 0f
            val tapUp = lastTapUpTime
            mode = if (tapUp != null && event.timeMillis - tapUp <= doubleTapTimeoutMillis) Mode.Drag else Mode.Cursor
            return if (mode == Mode.Drag) listOf(ButtonDown(MouseButton.Left)) else emptyList()
        }
        if (mode == Mode.Drag || mode == Mode.SwitchWindow) return emptyList()
        fingers[event.pointerId] = finger
        maxFingers = max(maxFingers, fingers.size)
        mode = when {
            fingers.size == 2 && mode == Mode.Cursor -> Mode.TwoFinger
            fingers.size == 3 && mode == Mode.TwoFinger -> Mode.ThreeFinger
            fingers.size == 4 && mode == Mode.ThreeFinger -> Mode.FourFinger
            else -> Mode.Done
        }
        when (mode) {
            Mode.TwoFinger -> {
                lastCentroidX = centroidX(); lastCentroidY = centroidY()
                remainderX = 0f; remainderY = 0f
                startDistance = distance()
                zoomNotchesSent = 0
            }
            Mode.ThreeFinger, Mode.FourFinger -> {
                originX = centroidX(); originY = centroidY()
            }
            else -> Unit
        }
        return emptyList()
    }

    private fun move(finger: Finger, event: TouchEvent): List<Message> {
        val dx = event.x - finger.x
        val dy = event.y - finger.y
        val dt = (event.timeMillis - finger.time).coerceAtLeast(4)
        finger.x = event.x; finger.y = event.y; finger.time = event.timeMillis
        if (hypot(finger.x - finger.downX, finger.y - finger.downY) > tapSlop) tapCancelled = true
        return when (mode) {
            Mode.Cursor, Mode.Drag -> moveCursor(dx, dy, hypot(dx, dy) / dt)
            Mode.TwoFinger -> {
                mode = when {
                    abs(distance() - startDistance) > tapSlop -> Mode.Zoom
                    hypot(centroidX() - lastCentroidX, centroidY() - lastCentroidY) > tapSlop -> Mode.Scroll
                    else -> Mode.TwoFinger
                }
                if (mode != Mode.TwoFinger) tapCancelled = true
                when (mode) {
                    Mode.Scroll -> scroll()
                    Mode.Zoom -> zoom()
                    else -> emptyList()
                }
            }
            Mode.Scroll -> scroll()
            Mode.Zoom -> zoom()
            Mode.ThreeFinger -> threeFingerSwipe()
            Mode.SwitchWindow -> switchWindow(centroidX() - originX)
            Mode.FourFinger -> fourFingerSwipe()
            Mode.Done -> emptyList()
        }
    }

    private fun threeFingerSwipe(): List<Message> {
        val dx = centroidX() - originX
        val dy = centroidY() - originY
        if (max(abs(dx), abs(dy)) < swipeStepPx) return emptyList()
        tapCancelled = true
        if (abs(dy) > abs(dx)) {
            mode = Mode.Done
            return if (dy < 0) chord(VK_LWIN, VK_TAB) else chord(VK_LWIN, VK_D)
        }
        mode = Mode.SwitchWindow
        windowSteps = 0
        return listOf(KeyDown(VK_MENU)) + switchWindow(dx)
    }

    /** Steps the Alt+Tab selection so it sits one window further for every [swipeStepPx] the fingers travelled. */
    private fun switchWindow(dx: Float): List<Message> {
        val target = (dx / swipeStepPx).toInt()
        val messages = mutableListOf<Message>()
        while (windowSteps < target) { messages += chord(VK_TAB); windowSteps++ }
        while (windowSteps > target) { messages += chord(VK_SHIFT, VK_TAB); windowSteps-- }
        return messages
    }

    private fun fourFingerSwipe(): List<Message> {
        val dx = centroidX() - originX
        val dy = centroidY() - originY
        if (max(abs(dx), abs(dy)) < swipeStepPx) return emptyList()
        tapCancelled = true
        mode = Mode.Done
        if (abs(dy) > abs(dx)) return emptyList()
        return chord(VK_CONTROL, VK_LWIN, if (dx < 0) VK_RIGHT else VK_LEFT)
    }

    /** Presses [keys] in order and releases them in reverse, like a key combination typed by hand. */
    private fun chord(vararg keys: Int): List<Message> = keys.map { KeyDown(it) } + keys.reversed().map { KeyUp(it) }

    private fun centroidX() = fingers.values.sumOf { it.x.toDouble() }.toFloat() / fingers.size
    private fun centroidY() = fingers.values.sumOf { it.y.toDouble() }.toFloat() / fingers.size

    private fun distance(): Float {
        val (a, b) = fingers.values.toList()
        return hypot(a.x - b.x, a.y - b.y)
    }

    private fun zoom(): List<Message> {
        val notches = ((distance() - startDistance) / zoomStepPx).toInt()
        val delta = (notches - zoomNotchesSent) * WHEEL_NOTCH
        zoomNotchesSent = notches
        return if (delta == 0) emptyList() else listOf(Zoom(delta))
    }

    private fun scroll(): List<Message> {
        val x = centroidX()
        val y = centroidY()
        // Natural: fingers moving left reveal content to the right; fingers moving down reveal content above.
        val direction = if (naturalScroll) 1 else -1
        remainderX -= (x - lastCentroidX) * scrollUnitsPerPx * direction
        remainderY += (y - lastCentroidY) * scrollUnitsPerPx * direction
        lastCentroidX = x; lastCentroidY = y
        val dx = remainderX.toInt()
        val dy = remainderY.toInt()
        if (dx == 0 && dy == 0) return emptyList()
        remainderX -= dx; remainderY -= dy
        return listOf(Scroll(dx, dy))
    }

    /** [speed] is the finger's speed in pixels per millisecond. */
    private fun moveCursor(dx: Float, dy: Float, speed: Float): List<Message> {
        val boost = ((speed - SLOW_SPEED) / (FAST_SPEED - SLOW_SPEED)).coerceIn(0f, 1f)
        val gain = sensitivity * (1 + acceleration * boost)
        remainderX += dx * gain
        remainderY += dy * gain
        val x = remainderX.toInt()
        val y = remainderY.toInt()
        if (x == 0 && y == 0) return emptyList()
        remainderX -= x; remainderY -= y
        return listOf(RelativeMove(x, y))
    }

    private fun up(event: TouchEvent): List<Message> {
        fingers.remove(event.pointerId)
        val endSwitch = if (mode == Mode.SwitchWindow) listOf(KeyUp(VK_MENU)) else emptyList()
        if (fingers.isNotEmpty()) {
            mode = Mode.Done
            return endSwitch
        }
        val isTap = !tapCancelled && event.timeMillis - contactStart <= tapTimeoutMillis
        val wasMode = mode
        lastTapUpTime = if (isTap && maxFingers == 1) event.timeMillis else null
        return endSwitch + when {
            wasMode == Mode.Drag -> listOf(ButtonUp(MouseButton.Left))
            isTap && maxFingers == 1 -> click(MouseButton.Left)
            isTap && maxFingers == 2 -> click(MouseButton.Right)
            isTap && maxFingers == 3 -> click(MouseButton.Middle)
            else -> emptyList()
        }
    }

    private fun click(button: MouseButton) = listOf(ButtonDown(button), ButtonUp(button))

    private companion object {
        const val WHEEL_NOTCH = 120

        /** Finger speeds (px/ms) below which acceleration adds nothing, and above which it adds all it can. */
        const val SLOW_SPEED = 0.25f
        const val FAST_SPEED = 1.75f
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
