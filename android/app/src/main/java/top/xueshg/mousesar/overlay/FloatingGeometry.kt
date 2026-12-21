package top.xueshg.mousesar.overlay

import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** The 悬浮窗's window on screen, in pixels. */
data class WindowRect(val x: Int, val y: Int, val width: Int, val height: Int)

/** Which edges a resize drag moves. */
enum class ResizeEdge(val left: Boolean, val right: Boolean, val bottom: Boolean) {
    Left(true, false, false),
    Right(false, true, false),
    Bottom(false, false, true),
    BottomLeft(true, false, true),
    BottomRight(false, true, true),
}

/** Window maths for the 悬浮窗: moving, resizing from an edge, and parking the collapsed ball at a screen edge. */
class FloatingGeometry(private val screenWidth: Int, private val screenHeight: Int, private val minWidth: Int, private val minHeight: Int) {
    /** A first window: two thirds of the narrow side wide, a bit taller than wide, near the lower right. */
    fun initial(): WindowRect {
        val width = max(minWidth, min(screenWidth, screenHeight) * 2 / 3)
        val height = max(minHeight, (width * 1.1f).roundToInt())
        return keepOnScreen(WindowRect(screenWidth - width, screenHeight - height - screenHeight / 8, width, height))
    }

    /** Restores a remembered window, fixing it up if the screen changed (rotation, another device). */
    fun restore(rect: WindowRect): WindowRect = keepOnScreen(
        rect.copy(width = rect.width.coerceIn(minWidth, max(minWidth, screenWidth)), height = rect.height.coerceIn(minHeight, max(minHeight, screenHeight))),
    )

    fun move(rect: WindowRect, dx: Float, dy: Float): WindowRect =
        keepOnScreen(rect.copy(x = rect.x + dx.roundToInt(), y = rect.y + dy.roundToInt()))

    /** Drags [edge] by the finger's travel; the opposite edges stay put, and the window never gets below the minimum. */
    fun resize(rect: WindowRect, edge: ResizeEdge, dx: Float, dy: Float): WindowRect {
        var left = rect.x
        var right = rect.x + rect.width
        var bottom = rect.y + rect.height
        if (edge.left) left = (left + dx.roundToInt()).coerceIn(0, right - minWidth)
        if (edge.right) right = (right + dx.roundToInt()).coerceIn(left + minWidth, screenWidth)
        if (edge.bottom) bottom = (bottom + dy.roundToInt()).coerceIn(rect.y + minHeight, screenHeight)
        return WindowRect(left, rect.y, right - left, bottom - rect.y)
    }

    /** Where the collapsed ball of [size] goes: the nearer side edge, at the same height (kept on screen). */
    fun parkBall(centerX: Int, centerY: Int, size: Int): Pair<Int, Int> {
        val x = if (centerX < screenWidth / 2) 0 else screenWidth - size
        return x to (centerY - size / 2).coerceIn(0, max(0, screenHeight - size))
    }

    private fun keepOnScreen(rect: WindowRect) = rect.copy(
        x = rect.x.coerceIn(0, max(0, screenWidth - rect.width)),
        y = rect.y.coerceIn(0, max(0, screenHeight - rect.height)),
    )
}
