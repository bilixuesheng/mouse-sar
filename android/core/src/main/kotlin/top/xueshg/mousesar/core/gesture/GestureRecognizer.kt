package top.xueshg.mousesar.core.gesture

import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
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
 * scroll; the content follows the fingers, like a Windows precision touchpad by default. Two fingers
 * spreading or pinching zoom (Ctrl + wheel) in whole wheel notches.
 *
 * @param tapSlop max finger travel (px) for a touch to still count as a tap.
 * @param tapTimeoutMillis max contact duration for a tap.
 * @param doubleTapTimeoutMillis max gap between a tap's lift and the next touch for that touch to drag.
 * @param scrollUnitsPerPx wheel units (120 = one notch) per pixel of two-finger travel.
 * @param zoomStepPx change in finger distance (px) for one zoom notch.
 */
class GestureRecognizer(
    private val tapSlop: Float = 24f,
    private val tapTimeoutMillis: Long = 250,
    private val doubleTapTimeoutMillis: Long = 300,
    private val scrollUnitsPerPx: Float = 1.5f,
    private val zoomStepPx: Float = 60f,
) {
    private class Finger(val downX: Float, val downY: Float, var x: Float, var y: Float)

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

    fun onTouch(event: TouchEvent): List<Message> {
        if (event.action == TouchAction.Down) return down(event)
        val finger = fingers[event.pointerId] ?: return emptyList()
        val moved = move(finger, event)
        return if (event.action == TouchAction.Up) moved + up(event) else moved
    }

    private fun down(event: TouchEvent): List<Message> {
        val finger = Finger(event.x, event.y, event.x, event.y)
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
        if (mode == Mode.Drag) return emptyList()
        fingers[event.pointerId] = finger
        maxFingers = max(maxFingers, fingers.size)
        mode = if (fingers.size == 2 && mode == Mode.Cursor) Mode.TwoFinger else Mode.Done
        if (mode == Mode.TwoFinger) {
            lastCentroidX = centroidX(); lastCentroidY = centroidY()
            remainderX = 0f; remainderY = 0f
            startDistance = distance()
            zoomNotchesSent = 0
        }
        return emptyList()
    }

    private fun move(finger: Finger, event: TouchEvent): List<Message> {
        val dx = event.x - finger.x
        val dy = event.y - finger.y
        finger.x = event.x; finger.y = event.y
        if (hypot(finger.x - finger.downX, finger.y - finger.downY) > tapSlop) tapCancelled = true
        return when (mode) {
            Mode.Cursor, Mode.Drag -> moveCursor(dx, dy)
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
            Mode.Done -> emptyList()
        }
    }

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
        // Fingers moving left reveal content to the right; fingers moving down reveal content above.
        remainderX -= (x - lastCentroidX) * scrollUnitsPerPx
        remainderY += (y - lastCentroidY) * scrollUnitsPerPx
        lastCentroidX = x; lastCentroidY = y
        val dx = remainderX.toInt()
        val dy = remainderY.toInt()
        if (dx == 0 && dy == 0) return emptyList()
        remainderX -= dx; remainderY -= dy
        return listOf(Scroll(dx, dy))
    }

    private fun moveCursor(dx: Float, dy: Float): List<Message> {
        remainderX += dx
        remainderY += dy
        val x = remainderX.toInt()
        val y = remainderY.toInt()
        if (x == 0 && y == 0) return emptyList()
        remainderX -= x; remainderY -= y
        return listOf(RelativeMove(x, y))
    }

    private fun up(event: TouchEvent): List<Message> {
        fingers.remove(event.pointerId)
        if (fingers.isNotEmpty()) {
            mode = Mode.Done
            return emptyList()
        }
        val isTap = !tapCancelled && event.timeMillis - contactStart <= tapTimeoutMillis
        val wasMode = mode
        lastTapUpTime = if (isTap && maxFingers == 1) event.timeMillis else null
        return when {
            wasMode == Mode.Drag -> listOf(ButtonUp(MouseButton.Left))
            isTap && maxFingers == 1 -> click(MouseButton.Left)
            isTap && maxFingers == 2 -> click(MouseButton.Right)
            else -> emptyList()
        }
    }

    private fun click(button: MouseButton) = listOf(ButtonDown(button), ButtonUp(button))

    private companion object {
        const val WHEEL_NOTCH = 120
    }
}
