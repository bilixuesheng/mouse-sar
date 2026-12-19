package top.xueshg.mousesar.core.gesture

import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.RelativeMove
import kotlin.math.abs
import kotlin.math.hypot

enum class TouchAction { Down, Move, Up }

/** One touch sample in touch-area pixels; [timeMillis] is any monotonic clock. */
data class TouchEvent(val pointerId: Int, val action: TouchAction, val x: Float, val y: Float, val timeMillis: Long)

/**
 * 手势识别器: turns the 触控板 touch event sequence into protocol messages.
 * Pure Kotlin, no Android framework classes. Currently: one-finger move and one-finger tap (left click).
 *
 * @param tapSlop max finger travel (px) for a touch to still count as a tap.
 * @param tapTimeoutMillis max finger-down duration for a tap.
 */
class GestureRecognizer(
    private val tapSlop: Float = 24f,
    private val tapTimeoutMillis: Long = 250,
) {
    private var pointerId: Int? = null
    private var downX = 0f
    private var downY = 0f
    private var downTime = 0L
    private var lastX = 0f
    private var lastY = 0f
    private var travelledBeyondSlop = false
    private var remainderX = 0f
    private var remainderY = 0f

    fun onTouch(event: TouchEvent): List<Message> = when (event.action) {
        TouchAction.Down -> {
            if (pointerId == null) start(event)
            emptyList()
        }
        TouchAction.Move -> if (event.pointerId == pointerId) moveTo(event) else emptyList()
        TouchAction.Up -> if (event.pointerId == pointerId) finish(event) else emptyList()
    }

    private fun start(event: TouchEvent) {
        pointerId = event.pointerId
        downX = event.x; downY = event.y; downTime = event.timeMillis
        lastX = event.x; lastY = event.y
        travelledBeyondSlop = false
        remainderX = 0f; remainderY = 0f
    }

    private fun moveTo(event: TouchEvent): List<Message> {
        if (hypot(event.x - downX, event.y - downY) > tapSlop) travelledBeyondSlop = true
        remainderX += event.x - lastX
        remainderY += event.y - lastY
        lastX = event.x; lastY = event.y
        val dx = remainderX.toInt()
        val dy = remainderY.toInt()
        if (dx == 0 && dy == 0) return emptyList()
        remainderX -= dx; remainderY -= dy
        return listOf(RelativeMove(dx, dy))
    }

    private fun finish(event: TouchEvent): List<Message> {
        val moved = moveTo(event)
        pointerId = null
        val isTap = !travelledBeyondSlop && abs(event.timeMillis - downTime) <= tapTimeoutMillis
        return if (isTap) moved + listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left)) else moved
    }
}
